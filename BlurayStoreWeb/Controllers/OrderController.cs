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

        // 2. Xác nhận Thanh toán & Lưu đơn hàng vào SQL Server
        [HttpPost]
        public async Task<IActionResult> Checkout(
            string lastName,
            string firstName,
            string contactPhone,
            string shippingAddress,
            string shippingCarrier,
            string paymentMethod,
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
                TempData["CartError"] = "Không thể thanh toán khi số lượng sản phẩm bằng 0!";
                return RedirectToAction("Index", "Cart");
            }

            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                var user = await _context.Users.FirstOrDefaultAsync(u => u.UserId == userId.Value);
                if (user == null) return RedirectToAction("Login", "Account");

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

                if (!string.IsNullOrWhiteSpace(couponCode))
                {
                    string code = couponCode.Trim().ToUpper();
                    var coupon = await _context.Coupons.FirstOrDefaultAsync(c =>
                        c.CouponCode == code && c.IsActive && c.ExpiryDate >= DateTime.Now && subTotal >= c.MinOrderValue);

                    if (coupon != null)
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

                var order = new Order
                {
                    OrderCode = $"ORD-{DateTime.Now:yyyyMMdd}-{new Random().Next(1000, 9999)}",
                    UserId = user.UserId,
                    ShippingAddress = fullShippingInfo,
                    ContactPhone = contactPhone.Trim(),
                    ShippingCarrier = shippingCarrier,
                    SubTotal = subTotal,
                    VatAmount = vatAmount,
                    ShippingFee = shippingFee,
                    CouponDiscount = couponDiscount,
                    VipPointsUsed = vipPointsUsed,
                    TotalAmount = totalAmount,
                    PaymentMethod = paymentMethod,
                    OrderStatus = paymentMethod == "COD" ? "Pending" : "Approved",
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
                    NewValue = $"Total: {totalAmount:N0} đ | Method: {paymentMethod}",
                    CreatedAt = DateTime.Now
                });

                var dbCart = await _context.CartItems.Where(c => c.UserId == user.UserId).ToListAsync();
                _context.CartItems.RemoveRange(dbCart);
                HttpContext.Session.Remove(CartSessionKey);

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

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

            var order = await _context.Orders
                .Include(o => o.User)
                .Include(o => o.OrderDetails)
                    .ThenInclude(od => od.Product)
                .AsNoTracking()
                .FirstOrDefaultAsync(o => o.OrderId == id && o.UserId == userId.Value);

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

        // 5. Hủy đơn hàng khi vẫn ở trạng thái Đã đặt (Pending) và hoàn tồn kho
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
                    TempData["CartError"] = "Chỉ có thể hủy đơn hàng khi đơn đang ở trạng thái Đã đặt (chờ duyệt).";
                    return RedirectToAction("MyOrders");
                }

                order.OrderStatus = "Cancelled";

                foreach (var detail in order.OrderDetails)
                {
                    var product = await _context.Products.FirstOrDefaultAsync(p => p.ProductId == detail.ProductId);
                    if (product != null)
                        product.StockQuantity += detail.Quantity;
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                TempData["CartSuccess"] = $"Đã hủy thành công đơn hàng {order.OrderCode}.";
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