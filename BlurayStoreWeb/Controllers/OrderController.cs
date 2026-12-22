using System.Text.Json;
using BlurayStoreWeb.Data;
using BlurayStoreWeb.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BlurayStoreWeb.Controllers
{
    public class OrderController : Controller
    {
        private readonly BlurayStoreDbContext _context;
        private const string CartSessionKey = "BLURAY_CART";

        public OrderController(BlurayStoreDbContext context)
        {
            _context = context;
        }

        private List<CartSessionItem> GetCartFromSession()
        {
            var json = HttpContext.Session.GetString(CartSessionKey);
            if (string.IsNullOrEmpty(json))
                return new List<CartSessionItem>();

            return JsonSerializer.Deserialize<List<CartSessionItem>>(json) ?? new List<CartSessionItem>();
        }

        // 1. Mở trang Thanh toán
        [HttpGet]
        public async Task<IActionResult> Checkout()
        {
            var userId = HttpContext.Session.GetInt32("UserId");
            if (!userId.HasValue)
            {
                TempData["Error"] = "Bạn cần đăng nhập hoặc đăng ký tài khoản để tiến hành thanh toán!";
                return RedirectToAction("Login", "Account");
            }

            var cart = GetCartFromSession();
            if (!cart.Any() || cart.Any(c => c.Quantity <= 0) || cart.Sum(c => c.Quantity) <= 0)
            {
                TempData["CartError"] = "Không thể thanh toán khi giỏ hàng trống hoặc có sản phẩm số lượng bằng 0!";
                return RedirectToAction("Index", "Cart");
            }

            var user = await _context.Users.AsNoTracking().FirstOrDefaultAsync(u => u.UserId == userId.Value);
            if (user == null)
                return RedirectToAction("Login", "Account");

            // Tự động tách Họ và Tên từ FullName để điền sẵn
            string fullName = (user.FullName ?? "").Trim();
            string defaultLastName = "";
            string defaultFirstName = fullName;
            int lastSpace = fullName.LastIndexOf(' ');
            if (lastSpace > 0)
            {
                defaultLastName = fullName.Substring(0, lastSpace).Trim();
                defaultFirstName = fullName.Substring(lastSpace + 1).Trim();
            }

            decimal subTotal = cart.Sum(c => c.LineTotal);
            decimal vatAmount = Math.Round(subTotal * 0.10m, 0);
            decimal shippingFee = subTotal >= 2000000 ? 0 : 30000;

            ViewBag.User = user;
            ViewBag.DefaultLastName = defaultLastName;
            ViewBag.DefaultFirstName = defaultFirstName;
            ViewBag.SubTotal = subTotal;
            ViewBag.VatAmount = vatAmount;
            ViewBag.ShippingFee = shippingFee;
            ViewBag.GrandTotal = subTotal + vatAmount + shippingFee;
            ViewBag.PreviewTransferCode = $"CV4K{DateTime.Now:MMddHHmm}";

            return View(cart);
        }

        // 2. Xác nhận Thanh toán & Lưu đơn hàng vào SQL Server (ACID Transaction)
        [HttpPost]
        public async Task<IActionResult> Checkout(
            string? lastName,
            string? firstName,
            string? contactPhone,
            string? shippingAddress,
            string? shippingCarrier,
            string? paymentMethod,
            string? couponCode,
            bool useVipPoints = false)
        {
            var userId = HttpContext.Session.GetInt32("UserId");
            if (!userId.HasValue)
            {
                TempData["Error"] = "Vui lòng đăng nhập tài khoản trước khi đặt hàng!";
                return RedirectToAction("Login", "Account");
            }

            var cart = GetCartFromSession();
            if (!cart.Any() || cart.Any(c => c.Quantity <= 0) || cart.Sum(c => c.Quantity) <= 0)
            {
                TempData["CartError"] = "Không thể thanh toán khi giỏ hàng trống hoặc có sản phẩm số lượng bằng 0!";
                return RedirectToAction("Index", "Cart");
            }

            // Chặn trường hợp xóa thuộc tính required bằng F12 để gửi form rỗng
            if (string.IsNullOrWhiteSpace(contactPhone) || string.IsNullOrWhiteSpace(shippingAddress))
            {
                TempData["CartError"] = "Vui lòng nhập đầy đủ số điện thoại và địa chỉ giao hàng!";
                return RedirectToAction("Index", "Cart");
            }

            string safePaymentMethod = string.IsNullOrWhiteSpace(paymentMethod) ? "COD" : paymentMethod.Trim();
            string safeShippingCarrier = string.IsNullOrWhiteSpace(shippingCarrier) ? "Giao Hàng Nhanh" : shippingCarrier.Trim();

            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                var user = await _context.Users.FirstOrDefaultAsync(u => u.UserId == userId.Value);
                if (user == null)
                {
                    await transaction.RollbackAsync();
                    return RedirectToAction("Login", "Account");
                }

                decimal subTotal = 0;

                foreach (var item in cart)
                {
                    var product = await _context.Products
                        .Include(p => p.DiscSpecification)
                        .FirstOrDefaultAsync(p => p.ProductId == item.ProductId);

                    if (product == null || product.StockQuantity < item.Quantity)
                    {
                        await transaction.RollbackAsync();
                        TempData["CartError"] = $"Sản phẩm [{item.ProductName}] không đủ tồn kho (Còn {product?.StockQuantity ?? 0}).";
                        return RedirectToAction("Index", "Cart");
                    }

                    // Luôn tính lại giá gốc từ SQL Server để chống sửa giá qua F12
                    decimal finalUnitPrice = product.ProductType == "Disc"
                        ? CartSessionItem.CalculateFormatPrice(product.Price, product.DiscSpecification?.Resolution, item.SelectedFormat)
                        : product.Price;

                    item.UnitPrice = finalUnitPrice;
                    product.StockQuantity -= item.Quantity;
                    subTotal += finalUnitPrice * item.Quantity;
                }

                decimal vatAmount = Math.Round(subTotal * 0.10m, 0);
                decimal shippingFee = subTotal >= 2000000 ? 0 : 30000;
                decimal couponDiscount = 0;

                // Kiểm tra mã giảm giá chi tiết và báo rõ lý do nếu không hợp lệ
                if (!string.IsNullOrWhiteSpace(couponCode))
                {
                    string code = couponCode.Trim().ToUpper();
                    var coupon = await _context.Coupons.FirstOrDefaultAsync(c => c.CouponCode == code);

                    if (coupon == null)
                    {
                        await transaction.RollbackAsync();
                        TempData["CartError"] = $"Mã giảm giá [{code}] không tồn tại.";
                        return RedirectToAction("Index", "Cart");
                    }

                    if (!coupon.IsActive || coupon.ExpiryDate < DateTime.Now)
                    {
                        await transaction.RollbackAsync();
                        TempData["CartError"] = $"Mã giảm giá [{code}] đã hết hiệu lực.";
                        return RedirectToAction("Index", "Cart");
                    }

                    if (subTotal < coupon.MinOrderValue)
                    {
                        await transaction.RollbackAsync();
                        TempData["CartError"] = $"Mã [{code}] yêu cầu tiền hàng tối thiểu {coupon.MinOrderValue:N0} đ.";
                        return RedirectToAction("Index", "Cart");
                    }

                    couponDiscount = coupon.DiscountAmount;
                }

                decimal beforeVipTotal = Math.Max(0, subTotal + vatAmount + shippingFee - couponDiscount);
                decimal vipPointsUsed = 0;

                if (useVipPoints && user.VipPoints > 0)
                {
                    vipPointsUsed = Math.Min(user.VipPoints, beforeVipTotal);
                    user.VipPoints -= vipPointsUsed;
                }

                decimal totalAmount = Math.Max(0, beforeVipTotal - vipPointsUsed);
                string receiverFullName = $"{lastName?.Trim()} {firstName?.Trim()}".Trim();
                string fullShippingInfo = string.IsNullOrEmpty(receiverFullName)
                    ? shippingAddress.Trim()
                    : $"Người nhận: {receiverFullName} | Địa chỉ: {shippingAddress.Trim()}";

                //Gửi dữ liệu đặt đơn lên SQL
                var order = new Order
                {
                    OrderCode = $"ORD-{DateTime.Now:yyyyMMdd}-{Random.Shared.Next(1000, 9999)}",
                    UserId = user.UserId,
                    ShippingAddress = fullShippingInfo,
                    ContactPhone = contactPhone.Trim(),
                    ShippingCarrier = safeShippingCarrier,
                    SubTotal = subTotal,
                    VatAmount = vatAmount,
                    ShippingFee = shippingFee,
                    CouponDiscount = couponDiscount,
                    VipPointsUsed = vipPointsUsed,
                    TotalAmount = totalAmount,
                    PaymentMethod = safePaymentMethod,
                    OrderStatus = safePaymentMethod == "COD" ? "Pending" : "Approved",
                    CreatedAt = DateTime.Now
                };

                _context.Orders.Add(order);
                await _context.SaveChangesAsync();

                foreach (var item in cart)
                {
                    _context.OrderDetails.Add(new OrderDetail
                    {
                        OrderId = order.OrderId,
                        ProductId = item.ProductId,
                        Quantity = item.Quantity,
                        UnitPrice = item.UnitPrice
                    });
                }

                decimal earnedVip = Math.Round(totalAmount * 0.01m, 0);
                user.VipPoints += earnedVip;

                _context.SystemAuditLogs.Add(new SystemAuditLog
                {
                    UserId = user.UserId,
                    ActionType = "CreateOrder",
                    TableName = "Orders",
                    RecordId = order.OrderCode,
                    NewValue = $"Total: {totalAmount:N0} đ | Method: {safePaymentMethod}",
                    CreatedAt = DateTime.Now
                });

                var dbCart = await _context.CartItems.Where(c => c.UserId == user.UserId).ToListAsync();
                _context.CartItems.RemoveRange(dbCart);
                HttpContext.Session.Remove(CartSessionKey);

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();
                //Cộng điểm
                TempData["OrderSuccess"] = $"Thanh toán & đặt hàng thành công! Mã đơn {order.OrderCode}. Bạn được tích lũy thêm +{earnedVip:N0} điểm VIP.";
                return RedirectToAction("Invoice", new { id = order.OrderId });
            }
            catch
            {
                await transaction.RollbackAsync();
                TempData["CartError"] = "Có lỗi xảy ra khi xử lý đơn hàng. Dữ liệu đã được hoàn tác an toàn.";
                return RedirectToAction("Index", "Cart");
            }
        }

        // 3. Trang Hóa đơn chi tiết sau khi thanh toán thành công
        public async Task<IActionResult> Invoice(int id)
        {
            var userId = HttpContext.Session.GetInt32("UserId");
            if (!userId.HasValue)
                return RedirectToAction("Login", "Account");

            var role = HttpContext.Session.GetString("Role");

            // Khách chỉ xem được hóa đơn của chính mình; Admin được xem để đối soát
            var order = await _context.Orders
                .Include(o => o.User)
                .Include(o => o.OrderDetails)
                    .ThenInclude(od => od.Product)
                .AsNoTracking()
                .FirstOrDefaultAsync(o => o.OrderId == id && (o.UserId == userId.Value || role == "Admin"));

            if (order == null) return NotFound();

            return View(order);
        }

        // 4. Trang Lịch sử đơn hàng & Tình trạng giao hàng của khách đã đăng nhập
        public async Task<IActionResult> MyOrders(string? status)
        {
            var userId = HttpContext.Session.GetInt32("UserId");
            if (!userId.HasValue)
            {
                TempData["Error"] = "Vui lòng đăng nhập để xem lịch sử đơn hàng của bạn.";
                return RedirectToAction("Login", "Account");
            }

            var user = await _context.Users.AsNoTracking().FirstOrDefaultAsync(u => u.UserId == userId.Value);
            var query = _context.Orders
                .Include(o => o.OrderDetails)
                    .ThenInclude(od => od.Product)
        //Khách đọc đơn chỉ có ID của mình
                .Where(o => o.UserId == userId.Value)
                .AsNoTracking()
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(status))
            {
                if (status == "Approved")
                    query = query.Where(o => o.OrderStatus == "Approved" || o.OrderStatus == "Paid");
                else
                    query = query.Where(o => o.OrderStatus == status);
            }

            var orders = await query.OrderByDescending(o => o.CreatedAt).ToListAsync();

            ViewBag.User = user;
            ViewBag.CurrentStatus = status;
            return View(orders);
        }

        // 5. Hủy đơn hàng khi vẫn ở trạng thái Đã đặt (Pending): hoàn tồn kho, điều chỉnh điểm VIP & ghi Audit Log
        [HttpPost]
        public async Task<IActionResult> CancelOrder(int id)
        {
            var userId = HttpContext.Session.GetInt32("UserId");
            if (!userId.HasValue)
                return RedirectToAction("Login", "Account");

            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                var order = await _context.Orders
                    .Include(o => o.OrderDetails)
                    .FirstOrDefaultAsync(o => o.OrderId == id && o.UserId == userId.Value);

                if (order == null || order.OrderStatus != "Pending")
                {
                    await transaction.RollbackAsync();
                    TempData["CartError"] = "Chỉ có thể hủy đơn hàng khi đơn đang ở trạng thái Đã đặt (chờ duyệt).";
                    return RedirectToAction("MyOrders");
                }

                order.OrderStatus = "Cancelled";

                // 1. Hoàn lại tồn kho từng sản phẩm
                foreach (var detail in order.OrderDetails)
                {
                    var product = await _context.Products.FirstOrDefaultAsync(p => p.ProductId == detail.ProductId);
                    if (product != null)
                        product.StockQuantity += detail.Quantity;
                }

                // 2. Thu hồi điểm VIP đã thưởng từ đơn này và hoàn trả điểm VIP khách đã dùng
                var orderUser = await _context.Users.FirstOrDefaultAsync(u => u.UserId == order.UserId);
                if (orderUser != null)
                {
                    decimal earnedToRevert = Math.Round(order.TotalAmount * 0.01m, 0);
                    orderUser.VipPoints = Math.Max(0, orderUser.VipPoints - earnedToRevert + order.VipPointsUsed);
                }

                // 3. Lưu vết kiểm toán vào SystemAuditLogs
                _context.SystemAuditLogs.Add(new SystemAuditLog
                {
                    UserId = userId.Value,
                    ActionType = "CancelOrder",
                    TableName = "Orders",
                    RecordId = order.OrderCode,
                    OldValue = "Pending",
                    NewValue = "Cancelled (Hoàn kho & điều chỉnh điểm VIP)",
                    CreatedAt = DateTime.Now
                });

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                TempData["CartSuccess"] = $"Đã hủy đơn hàng {order.OrderCode}, hoàn tồn kho và cập nhật lại điểm VIP.";
                return RedirectToAction("MyOrders");
            }
            catch
            {
                await transaction.RollbackAsync();
                TempData["CartError"] = "Không thể hủy đơn hàng lúc này. Vui lòng thử lại.";
                return RedirectToAction("MyOrders");
            }
        }
    }
}