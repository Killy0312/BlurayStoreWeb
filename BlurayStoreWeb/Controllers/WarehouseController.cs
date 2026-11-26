using BlurayStoreWeb.Data;
using BlurayStoreWeb.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BlurayStoreWeb.Controllers
{
    public class WarehouseController : Controller
    {
        private readonly BlurayStoreDbContext _context;

        public WarehouseController(BlurayStoreDbContext context)
        {
            _context = context;
        }

        private bool IsWarehouseOrAdmin()
        {
            var userId = HttpContext.Session.GetInt32("UserId");
            var role = HttpContext.Session.GetString("Role");
            return userId != null && (role == "WarehouseStaff" || role == "Admin");
        }

        private IActionResult AccessDeniedRedirect()
        {
            TempData["Error"] = "Bạn cần đăng nhập bằng tài khoản Nhân viên Kho hoặc Quản trị viên để truy cập khu vực này.";
            return RedirectToAction("Login", "Account");
        }

        // 1. TỔNG QUAN TỒN KHO & CẢNH BÁO TỒN KHO THẤP
        public async Task<IActionResult> Index(string? filter, string? search)
        {
            if (!IsWarehouseOrAdmin()) return AccessDeniedRedirect();

            var allProducts = await _context.Products
                .Include(p => p.Brand)
                .Include(p => p.DiscSpecification)
                .AsNoTracking()
                .ToListAsync();

            var filtered = allProducts.AsEnumerable();

            if (filter == "low")
                filtered = filtered.Where(p => p.StockQuantity < p.MinStockAlert);
            else if (filter == "out")
                filtered = filtered.Where(p => p.StockQuantity <= 0);
            else if (filter == "preorder")
                filtered = filtered.Where(p => p.IsPreOrder);

            if (!string.IsNullOrWhiteSpace(search))
            {
                string kw = search.Trim();
                filtered = filtered.Where(p =>
                    p.ProductName.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                    p.Sku.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                    p.Brand.BrandName.Contains(kw, StringComparison.OrdinalIgnoreCase));
            }

            // Đưa sản phẩm sắp hết hàng lên đầu danh sách
            var result = filtered
                .OrderBy(p => p.StockQuantity >= p.MinStockAlert)
                .ThenBy(p => p.StockQuantity)
                .ToList();

            ViewBag.TotalSku = allProducts.Count;
            ViewBag.LowStockCount = allProducts.Count(p => p.StockQuantity < p.MinStockAlert);
            ViewBag.OutOfStockCount = allProducts.Count(p => p.StockQuantity <= 0);
            ViewBag.PreOrderCount = allProducts.Count(p => p.IsPreOrder);
            ViewBag.ReadyToShipCount = await _context.Orders
                .CountAsync(o => o.OrderStatus == "Approved" || o.OrderStatus == "Paid");

            ViewBag.CurrentFilter = filter ?? "";
            ViewBag.CurrentSearch = search ?? "";

            return View(result);
        }

        // 2. BẬT / TẮT TRẠNG THÁI PRE-ORDER (KHI ẤN PHẨM CHÍNH THỨC VỀ KHO)
        [HttpPost]
        public async Task<IActionResult> TogglePreOrder(int productId)
        {
            if (!IsWarehouseOrAdmin()) return AccessDeniedRedirect();

            var product = await _context.Products.FirstOrDefaultAsync(p => p.ProductId == productId);
            if (product == null) return RedirectToAction("Index");

            int staffId = HttpContext.Session.GetInt32("UserId")!.Value;
            bool oldVal = product.IsPreOrder;
            product.IsPreOrder = !product.IsPreOrder;

            _context.SystemAuditLogs.Add(new SystemAuditLog
            {
                UserId = staffId,
                ActionType = "TogglePreOrder",
                TableName = "Products",
                RecordId = product.Sku,
                OldValue = oldVal ? "Pre-Order" : "InStock",
                NewValue = product.IsPreOrder ? "Pre-Order" : "InStock",
                CreatedAt = DateTime.Now
            });

            await _context.SaveChangesAsync();
            TempData["WarehouseSuccess"] = $"Đã chuyển [{product.ProductName}] sang trạng thái {(product.IsPreOrder ? "Đặt trước (Pre-order)" : "Sẵn hàng bán ngay")}.";
            return RedirectToAction("Index");
        }

        // 3. MỞ FORM LẬP PHIẾU NHẬP KHO (CÓ THỂ CHỌN SẴN 1 SẢN PHẨM TỪ NÚT NHẬP NHANH)
        [HttpGet]
        public async Task<IActionResult> CreateReceipt(int? productId)
        {
            if (!IsWarehouseOrAdmin()) return AccessDeniedRedirect();

            var products = await _context.Products
                .Include(p => p.Brand)
                .AsNoTracking()
                .OrderBy(p => p.StockQuantity)
                .ThenBy(p => p.ProductName)
                .ToListAsync();

            ViewBag.Products = products;
            ViewBag.SelectedProductId = productId;
            return View();
        }

        // 4. LƯU PHIẾU NHẬP KHO, CỘNG TỒN KHO & TÍNH GIÁ VỐN BÌNH QUÂN (ACID TRANSACTION)
        [HttpPost]
        public async Task<IActionResult> CreateReceipt(
            string supplierName,
            int[] productIds,
            int[] quantities,
            decimal[] importCosts)
        {
            if (!IsWarehouseOrAdmin()) return AccessDeniedRedirect();

            if (string.IsNullOrWhiteSpace(supplierName) || productIds == null || productIds.Length == 0)
            {
                TempData["WarehouseError"] = "Vui lòng nhập tên nhà cung cấp và chọn ít nhất 1 sản phẩm nhập kho.";
                return RedirectToAction("CreateReceipt");
            }

            int staffId = HttpContext.Session.GetInt32("UserId")!.Value;

            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                var receipt = new StockReceipt
                {
                    ReceiptCode = $"PNK-{DateTime.Now:yyyyMMdd}-{new Random().Next(1000, 9999)}",
                    WarehouseStaffId = staffId,
                    SupplierName = supplierName.Trim(),
                    TotalCost = 0,
                    CreatedAt = DateTime.Now
                };

                _context.StockReceipts.Add(receipt);
                await _context.SaveChangesAsync();

                decimal grandTotalCost = 0;
                int validLineCount = 0;

                for (int i = 0; i < productIds.Length; i++)
                {
                    int pid = productIds[i];
                    int qty = i < quantities.Length ? quantities[i] : 0;
                    decimal cost = i < importCosts.Length ? importCosts[i] : 0;

                    if (pid <= 0 || qty <= 0 || cost < 0) continue;

                    var product = await _context.Products.FirstOrDefaultAsync(p => p.ProductId == pid);
                    if (product == null) continue;

                    // Tính giá vốn bình quân gia quyền: (Tồn cũ * Giá vốn cũ + SL nhập * Giá nhập) / Tổng SL mới
                    int oldStock = Math.Max(0, product.StockQuantity);
                    decimal oldAvgCost = Convert.ToDecimal((object?)product.AverageCost ?? 0m);
                    int newTotalStock = oldStock + qty;

                    decimal newAvgCost = newTotalStock > 0
                        ? Math.Round(((oldStock * oldAvgCost) + (qty * cost)) / newTotalStock, 0)
                        : cost;

                    product.StockQuantity = newTotalStock;
                    product.AverageCost = newAvgCost;

                    _context.StockReceiptDetails.Add(new StockReceiptDetail
                    {
                        ReceiptId = receipt.ReceiptId,
                        ProductId = pid,
                        Quantity = qty,
                        ImportCost = cost
                    });

                    grandTotalCost += qty * cost;
                    validLineCount++;
                }

                if (validLineCount == 0)
                {
                    await transaction.RollbackAsync();
                    TempData["WarehouseError"] = "Không có dòng sản phẩm hợp lệ nào (số lượng nhập phải lớn hơn 0).";
                    return RedirectToAction("CreateReceipt");
                }

                receipt.TotalCost = grandTotalCost;

                _context.SystemAuditLogs.Add(new SystemAuditLog
                {
                    UserId = staffId,
                    ActionType = "CreateStockReceipt",
                    TableName = "StockReceipts",
                    RecordId = receipt.ReceiptCode,
                    NewValue = $"NCC: {receipt.SupplierName} | {validLineCount} mặt hàng | Tổng vốn: {grandTotalCost:N0} đ",
                    CreatedAt = DateTime.Now
                });

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                TempData["WarehouseSuccess"] = $"Đã lập phiếu nhập {receipt.ReceiptCode} thành công ({validLineCount} mặt hàng, tổng giá trị {grandTotalCost:N0} đ). Tồn kho và giá vốn bình quân đã được cập nhật.";
                return RedirectToAction("Receipts");
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                string err = ex.InnerException?.Message ?? ex.Message;
                TempData["WarehouseError"] = $"Lỗi khi lập phiếu nhập kho: {err}";
                return RedirectToAction("CreateReceipt");
            }
        }

        // 5. LỊCH SỬ PHIẾU NHẬP KHO
        public async Task<IActionResult> Receipts()
        {
            if (!IsWarehouseOrAdmin()) return AccessDeniedRedirect();

            var receipts = await _context.StockReceipts
                .Include(r => r.WarehouseStaff)
                .Include(r => r.StockReceiptDetails)
                    .ThenInclude(d => d.Product)
                .AsNoTracking()
                .OrderByDescending(r => r.CreatedAt)
                .ToListAsync();

            return View(receipts);
        }

        // 6. DANH SÁCH ĐƠN ĐÃ DUYỆT CHỜ KHO ĐÓNG GÓI & BÀN GIAO VẬN CHUYỂN
        public async Task<IActionResult> Shipments()
        {
            if (!IsWarehouseOrAdmin()) return AccessDeniedRedirect();

            var orders = await _context.Orders
                .Include(o => o.User)
                .Include(o => o.OrderDetails)
                    .ThenInclude(od => od.Product)
                .Where(o => o.OrderStatus == "Approved" || o.OrderStatus == "Paid" || o.OrderStatus == "Shipping")
                .AsNoTracking()
                .OrderBy(o => o.OrderStatus == "Shipping")
                .ThenByDescending(o => o.CreatedAt)
                .ToListAsync();

            return View(orders);
        }

        // 7. KHO XÁC NHẬN ĐÓNG GÓI & BÀN GIAO ĐƠN VỊ VẬN CHUYỂN
        [HttpPost]
        public async Task<IActionResult> DispatchOrder(int orderId, string? trackingNumber)
        {
            if (!IsWarehouseOrAdmin()) return AccessDeniedRedirect();

            var order = await _context.Orders.FirstOrDefaultAsync(o => o.OrderId == orderId);
            if (order == null || (order.OrderStatus != "Approved" && order.OrderStatus != "Paid"))
            {
                TempData["WarehouseError"] = "Đơn hàng không ở trạng thái Đã duyệt để xuất kho.";
                return RedirectToAction("Shipments");
            }

            int staffId = HttpContext.Session.GetInt32("UserId")!.Value;
            string oldStatus = order.OrderStatus;
            string cleanTracking = (trackingNumber ?? "").Trim();

            order.OrderStatus = "Shipping";
            order.TrackingNumber = string.IsNullOrEmpty(cleanTracking)
                ? $"VD-{DateTime.Now:yyyyMMdd}-{order.OrderId:D4}"
                : cleanTracking;

            _context.SystemAuditLogs.Add(new SystemAuditLog
            {
                UserId = staffId,
                ActionType = "DispatchShipment",
                TableName = "Orders",
                RecordId = order.OrderCode,
                OldValue = oldStatus,
                NewValue = $"Shipping | Tracking: {order.TrackingNumber}",
                CreatedAt = DateTime.Now
            });

            await _context.SaveChangesAsync();
            TempData["WarehouseSuccess"] = $"Đã xuất kho đơn {order.OrderCode} với mã vận đơn {order.TrackingNumber}.";
            return RedirectToAction("Shipments");
        }
    }
}