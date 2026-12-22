using BlurayStoreWeb.Data;
using BlurayStoreWeb.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BlurayStoreWeb.Controllers
{
    public class AdminController : Controller
    {
        private readonly BlurayStoreDbContext _context;
        private readonly ILogger<AdminController> _logger;

        // Bảng chuyển trạng thái hợp lệ: trạng thái hiện tại -> các trạng thái được phép chuyển tới.
        // Delivered / Completed / Cancelled không có trong bảng nên bị khóa hoàn toàn.
        private static readonly Dictionary<string, string[]> ValidTransitions = new()
        {
            ["Pending"] = new[] { "Approved", "Cancelled" },
            ["Approved"] = new[] { "Shipping", "Cancelled" },
            ["Paid"] = new[] { "Shipping", "Cancelled" },
            ["Shipping"] = new[] { "Delivered" }
        };

        public AdminController(BlurayStoreDbContext context, ILogger<AdminController> logger)
        {
            _context = context;
            _logger = logger;
        }

        private bool IsAdmin()
        {
            return HttpContext.Session.GetInt32("UserId") != null
                && HttpContext.Session.GetString("Role") == "Admin";
        }

        private IActionResult AccessDeniedRedirect()
        {
            TempData["Error"] = "Bạn cần đăng nhập bằng tài khoản Quản trị viên (Admin) để truy cập khu vực này.";
            return RedirectToAction("Login", "Account");
        }

        private IActionResult RedirectBack(string? returnAction)
        {
            return RedirectToAction(returnAction == "Dashboard" ? "Dashboard" : "Orders");
        }

        // 1. TRANG DASHBOARD TỔNG QUAN, THỐNG KÊ & NHẬT KÝ HỆ THỐNG
        public async Task<IActionResult> Dashboard()
        {
            if (!IsAdmin()) return AccessDeniedRedirect();
            //Đọc dữ liệu từ SQL
            var allOrders = await _context.Orders
                .Include(o => o.User)
                .Include(o => o.OrderDetails)
                    .ThenInclude(od => od.Product)
                .AsNoTracking()
                .OrderByDescending(o => o.CreatedAt)
                .ToListAsync();

            var lowStockProducts = await _context.Products
                .Include(p => p.Brand)
                .AsNoTracking()
                .Where(p => p.StockQuantity < p.MinStockAlert)
                .OrderBy(p => p.StockQuantity)
                .ToListAsync();

            var auditLogs = await _context.SystemAuditLogs
                .Include(l => l.User)
                .AsNoTracking()
                .OrderByDescending(l => l.CreatedAt)
                .Take(25)
                .ToListAsync();

            ViewBag.TotalRevenue = allOrders
                .Where(o => o.OrderStatus != "Cancelled")
                .Sum(o => o.TotalAmount);

            ViewBag.DeliveredRevenue = allOrders
                .Where(o => o.OrderStatus == "Delivered" || o.OrderStatus == "Completed")
                .Sum(o => o.TotalAmount);

            ViewBag.PendingCount = allOrders.Count(o => o.OrderStatus == "Pending");
            ViewBag.ApprovedCount = allOrders.Count(o => o.OrderStatus == "Approved" || o.OrderStatus == "Paid");
            ViewBag.ShippingCount = allOrders.Count(o => o.OrderStatus == "Shipping");
            ViewBag.DeliveredCount = allOrders.Count(o => o.OrderStatus == "Delivered" || o.OrderStatus == "Completed");
            ViewBag.TotalOrders = allOrders.Count;
            ViewBag.TotalUsers = await _context.Users.CountAsync();
            ViewBag.TotalProducts = await _context.Products.CountAsync();

            ViewBag.RecentOrders = allOrders.Take(8).ToList();
            ViewBag.LowStockProducts = lowStockProducts;
            ViewBag.AuditLogs = auditLogs;

            return View();
        }

        // 2. TRANG QUẢN LÝ & DUYỆT TẤT CẢ ĐƠN HÀNG
        public async Task<IActionResult> Orders(string? status, string? search)
        {
            if (!IsAdmin()) return AccessDeniedRedirect();

            var query = _context.Orders
                .Include(o => o.User)
                .Include(o => o.OrderDetails)
                    .ThenInclude(od => od.Product)
                .AsNoTracking()
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(status))
            {
                if (status == "Approved")
                    query = query.Where(o => o.OrderStatus == "Approved" || o.OrderStatus == "Paid");
                else if (status == "Delivered")
                    query = query.Where(o => o.OrderStatus == "Delivered" || o.OrderStatus == "Completed");
                else
                    query = query.Where(o => o.OrderStatus == status);
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                string kw = search.Trim();
                query = query.Where(o =>
                    o.OrderCode.Contains(kw) ||
                    o.ContactPhone.Contains(kw) ||
                    o.ShippingAddress.Contains(kw) ||
                    o.User.FullName.Contains(kw) ||
                    (o.TrackingNumber != null && o.TrackingNumber.Contains(kw)));
            }

            var orders = await query.OrderByDescending(o => o.CreatedAt).ToListAsync();

            ViewBag.CurrentStatus = status ?? "";
            ViewBag.CurrentSearch = search ?? "";
            ViewBag.TotalOrders = await _context.Orders.CountAsync(); // tổng số đơn, không phụ thuộc bộ lọc
            return View(orders);
        }

        // 3. CẬP NHẬT TRẠNG THÁI ĐƠN HÀNG (Pending -> Approved -> Shipping -> Delivered / Cancelled)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateOrderStatus(
            int orderId,
            string newStatus,
            string? trackingNumber,
            string? returnAction = "Orders")
        {
            if (!IsAdmin()) return AccessDeniedRedirect();

            var allowedStatuses = new[] { "Pending", "Approved", "Shipping", "Delivered", "Cancelled" };
            if (!allowedStatuses.Contains(newStatus))
            {
                TempData["AdminError"] = "Trạng thái cập nhật không hợp lệ.";
                return RedirectBack(returnAction);
            }

            int adminId = HttpContext.Session.GetInt32("UserId")!.Value;

            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                var order = await _context.Orders
                    .Include(o => o.OrderDetails)
                    .FirstOrDefaultAsync(o => o.OrderId == orderId);

                if (order == null)
                {
                    TempData["AdminError"] = "Không tìm thấy đơn hàng.";
                    return RedirectBack(returnAction);
                }

                if (order.OrderStatus == "Cancelled")
                {
                    TempData["AdminError"] = $"Đơn hàng {order.OrderCode} đã bị hủy trước đó nên không thể đổi trạng thái.";
                    return RedirectBack(returnAction);
                }

                // Chặn nhảy cóc / đi lùi trạng thái (ví dụ Delivered -> Pending)
                if (!ValidTransitions.TryGetValue(order.OrderStatus, out var nextStatuses)
                    || !nextStatuses.Contains(newStatus))
                {
                    TempData["AdminError"] = $"Không thể chuyển đơn {order.OrderCode} từ \"{GetStatusText(order.OrderStatus)}\" sang \"{GetStatusText(newStatus)}\".";
                    return RedirectBack(returnAction);
                }

                string oldStatus = order.OrderStatus;
                //Cập nhật dữ liệu lên SQL
                order.OrderStatus = newStatus;

                // Khi chuyển sang Đang giao -> lưu mã vận đơn (nếu bỏ trống thì tự sinh mã)
                if (newStatus == "Shipping")
                {
                    string cleanTracking = (trackingNumber ?? "").Trim();
                    if (!string.IsNullOrEmpty(cleanTracking))
                    {
                        order.TrackingNumber = cleanTracking;
                    }
                    else if (string.IsNullOrEmpty(order.TrackingNumber))
                    {
                        order.TrackingNumber = $"VD-{DateTime.Now:yyyyMMdd}-{order.OrderId:D4}";
                    }
                }

                // Khi Admin hủy đơn -> hoàn trả lại số lượng tồn kho cho từng sản phẩm
                if (newStatus == "Cancelled")
                {
                    foreach (var detail in order.OrderDetails)
                    {
                        var product = await _context.Products.FirstOrDefaultAsync(p => p.ProductId == detail.ProductId);
                        if (product != null)
                        {
                            product.StockQuantity += detail.Quantity;
                        }
                    }
                }

                // Lưu vết kiểm toán vào SystemAuditLogs
                string newValLog = string.IsNullOrEmpty(order.TrackingNumber)
                    ? newStatus
                    : $"{newStatus} | Tracking: {order.TrackingNumber}";

                _context.SystemAuditLogs.Add(new SystemAuditLog
                {
                    UserId = adminId,
                    ActionType = "UpdateOrderStatus",
                    TableName = "Orders",
                    RecordId = order.OrderCode,
                    OldValue = oldStatus,
                    NewValue = newValLog,
                    CreatedAt = DateTime.Now
                });

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                TempData["AdminSuccess"] = $"Đã cập nhật đơn {order.OrderCode}: {GetStatusText(oldStatus)} → {GetStatusText(newStatus)}.";
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();

                // Chi tiết lỗi chỉ ghi log (xem ở cửa sổ Output / Console khi chạy), không hiện cho người dùng
                _logger.LogError(ex, "Lỗi cập nhật trạng thái đơn hàng {OrderId} sang {NewStatus}", orderId, newStatus);
                TempData["AdminError"] = "Không thể cập nhật trạng thái đơn hàng. Vui lòng thử lại hoặc liên hệ quản trị hệ thống.";
            }

            return RedirectBack(returnAction);
        }

        // 4. TRANG QUẢN LÝ TÀI KHOẢN & PHÂN QUYỀN
        public async Task<IActionResult> Users()
        {
            if (!IsAdmin()) return AccessDeniedRedirect();

            var users = await _context.Users
                .Include(u => u.Orders)
                .AsNoTracking()
                .OrderByDescending(u => u.CreatedAt)
                .ToListAsync();

            ViewBag.CurrentAdminId = HttpContext.Session.GetInt32("UserId");
            return View(users);
        }

        // 5. ĐỔI QUYỀN TÀI KHOẢN (Customer / WarehouseStaff / Admin)
        // Gợi ý: thêm [ValidateAntiForgeryToken] sau khi kiểm tra form trong Users.cshtml dùng asp-action
        [HttpPost]
        public async Task<IActionResult> UpdateUserRole(int userId, string newRole)
        {
            if (!IsAdmin()) return AccessDeniedRedirect();

            int currentAdminId = HttpContext.Session.GetInt32("UserId")!.Value;
            if (userId == currentAdminId)
            {
                TempData["AdminError"] = "Không thể tự thay đổi quyền của tài khoản Admin đang đăng nhập.";
                return RedirectToAction("Users");
            }

            var allowedRoles = new[] { "Customer", "WarehouseStaff", "Admin" };
            if (!allowedRoles.Contains(newRole))
            {
                TempData["AdminError"] = "Vai trò phân quyền không hợp lệ.";
                return RedirectToAction("Users");
            }

            var user = await _context.Users.FirstOrDefaultAsync(u => u.UserId == userId);
            if (user == null) return RedirectToAction("Users");

            string oldRole = user.Role;
            user.Role = newRole;

            _context.SystemAuditLogs.Add(new SystemAuditLog
            {
                UserId = currentAdminId,
                ActionType = "UpdateUserRole",
                TableName = "Users",
                RecordId = user.UserId.ToString(),
                OldValue = oldRole,
                NewValue = newRole,
                CreatedAt = DateTime.Now
            });

            await _context.SaveChangesAsync();
            TempData["AdminSuccess"] = $"Đã đổi quyền tài khoản {user.Email} từ {oldRole} sang {newRole}.";
            return RedirectToAction("Users");
        }

        // 6. KHÓA / MỞ KHÓA TÀI KHOẢN
        // Gợi ý: thêm [ValidateAntiForgeryToken] sau khi kiểm tra form trong Users.cshtml dùng asp-action
        [HttpPost]
        public async Task<IActionResult> ToggleUserActive(int userId)
        {
            if (!IsAdmin()) return AccessDeniedRedirect();

            int currentAdminId = HttpContext.Session.GetInt32("UserId")!.Value;
            if (userId == currentAdminId)
            {
                TempData["AdminError"] = "Không thể tự khóa tài khoản đang đăng nhập.";
                return RedirectToAction("Users");
            }

            var user = await _context.Users.FirstOrDefaultAsync(u => u.UserId == userId);
            if (user == null) return RedirectToAction("Users");

            bool oldState = user.IsActive;
            user.IsActive = !user.IsActive;

            _context.SystemAuditLogs.Add(new SystemAuditLog
            {
                UserId = currentAdminId,
                ActionType = "ToggleUserActive",
                TableName = "Users",
                RecordId = user.UserId.ToString(),
                OldValue = oldState ? "Active" : "Locked",
                NewValue = user.IsActive ? "Active" : "Locked",
                CreatedAt = DateTime.Now
            });

            await _context.SaveChangesAsync();
            TempData["AdminSuccess"] = $"Đã {(user.IsActive ? "mở khóa" : "khóa")} tài khoản {user.Email}.";
            return RedirectToAction("Users");
        }

        private static string GetStatusText(string status) => status switch
        {
            "Pending" => "Đã đặt (Chờ duyệt)",
            "Approved" or "Paid" => "Đã duyệt",
            "Shipping" => "Đang giao",
            "Delivered" or "Completed" => "Đã giao thành công",
            "Cancelled" => "Đã hủy",
            _ => status
        };
    }
}