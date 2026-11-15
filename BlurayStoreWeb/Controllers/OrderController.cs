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

        // 1. MỞ TRANG THANH TOÁN (KIỂM TRA ĐĂNG NHẬP & SỐ LƯỢNG > 0)
        [HttpGet]
        public async Task<IActionResult> Checkout()
        {
            // Chặn thanh toán nếu chưa đăng nhập / đăng ký tài khoản
            var userId = HttpContext.Session.GetInt32("UserId");
            if (!userId.HasValue)
            {
                TempData["Error"] = "Bạn cần đăng nhập hoặc đăng ký tài khoản để tiến hành thanh toán!";
                return RedirectToAction("Login", "Account");
            }

            var cart = GetCartFromSession();

            // Chặn thanh toán nếu giỏ hàng trống hoặc có sản phẩm số lượng bằng 0
            if (!cart.Any() || cart.Any(c => c.Quantity <= 0) || cart.Sum(c => c.Quantity) <= 0)
            {
                TempData["CartError"] = "Không thể thanh toán khi giỏ hàng trống hoặc có sản phẩm số lượng bằng 0!";
                return RedirectToAction("Index", "Cart");
            }

            var user = await _context.Users.AsNoTracking().FirstOrDefaultAsync(u => u.UserId == userId.Value);
            if (user == null)
                return RedirectToAction("Login", "Account");

            decimal subTotal = cart.Sum(c => c.LineTotal);
            decimal vatAmount = Math.Round(subTotal * 0.10m, 0); // Thuế VAT 10%
            decimal shippingFee = subTotal >= 2000000 ? 0 : 30000; // Miễn phí ship đơn từ 2 triệu

            ViewBag.User = user;
            ViewBag.SubTotal = subTotal;
            ViewBag.VatAmount = vatAmount;
            ViewBag.ShippingFee = shippingFee;
            ViewBag.GrandTotal = subTotal + vatAmount + shippingFee;

            return View(cart);
        }

        // 2. XÁC NHẬN ĐẶT HÀNG, KHÓA TỒN KHO TRANSACTION & XUẤT HÓA ĐƠN (UC_BH_01)
        [HttpPost]
        public async Task<IActionResult> Checkout(
            string shippingAddress,
            string contactPhone,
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

            // Mở Transaction khóa dữ liệu chống bán vượt tồn kho (FR-05, NFR-02)
            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                var user = await _context.Users.FirstOrDefaultAsync(u => u.UserId == userId.Value);
                if (user == null) return RedirectToAction("Login", "Account");

                decimal subTotal = 0;

                // Kiểm tra tồn kho thực tế từng sản phẩm (Luồng ngoại lệ 2a - Out of Stock)
                foreach (var item in cart)
                {
                    var product = await _context.Products.FirstOrDefaultAsync(p => p.ProductId == item.ProductId);
                    if (product == null || product.StockQuantity < item.Quantity)
                    {
                        await transaction.RollbackAsync();
                        TempData["CartError"] = $"Sản phẩm [{item.ProductName}] hiện không đủ số lượng tồn kho (Còn {product?.StockQuantity ?? 0}).";
                        return RedirectToAction("Index", "Cart");
                    }

                    // Trừ tồn kho tức thời (FR-05)
                    product.StockQuantity -= item.Quantity;
                    subTotal += product.Price * item.Quantity;
                }

                decimal vatAmount = Math.Round(subTotal * 0.10m, 0);
                decimal shippingFee = subTotal >= 2000000 ? 0 : 30000;
                decimal couponDiscount = 0;

                // Luồng thay thế 4a: Áp dụng mã Coupon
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

                // Luồng thay thế 4a: Khấu trừ điểm tích lũy VIP
                if (useVipPoints && user.VipPoints > 0)
                {
                    vipPointsUsed = Math.Min(user.VipPoints, beforeVipTotal);
                    user.VipPoints -= vipPointsUsed;
                }

                decimal totalAmount = Math.Max(0, beforeVipTotal - vipPointsUsed);

                // Tạo đơn hàng mới
                var order = new Order
                {
                    OrderCode = $"ORD-{DateTime.Now:yyyyMMdd}-{new Random().Next(1000, 9999)}",
                    UserId = user.UserId,
                    ShippingAddress = shippingAddress,
                    ContactPhone = contactPhone,
                    ShippingCarrier = shippingCarrier,
                    SubTotal = subTotal,
                    VatAmount = vatAmount,
                    ShippingFee = shippingFee,
                    CouponDiscount = couponDiscount,
                    VipPointsUsed = vipPointsUsed,
                    TotalAmount = totalAmount,
                    PaymentMethod = paymentMethod,
                    OrderStatus = paymentMethod == "COD" ? "Pending" : "Paid",
                    CreatedAt = DateTime.Now
                };

                _context.Orders.Add(order);
                await _context.SaveChangesAsync();

                // Lưu chi tiết đơn hàng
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

                // Tích lũy 1% điểm thưởng VIP cho đơn hàng mới (FR-10)
                decimal earnedVip = Math.Round(totalAmount * 0.01m, 0);
                user.VipPoints += earnedVip;

                // Ghi nhật ký kiểm toán hệ thống (NFR-03)
                _context.SystemAuditLogs.Add(new SystemAuditLog
                {
                    UserId = user.UserId,
                    ActionType = "CreateOrder",
                    TableName = "Orders",
                    RecordId = order.OrderCode,
                    NewValue = $"Total: {totalAmount:N0} đ | Method: {paymentMethod}",
                    CreatedAt = DateTime.Now
                });

                // Xóa giỏ hàng trong CSDL và Session
                var dbCart = await _context.CartItems.Where(c => c.UserId == user.UserId).ToListAsync();
                _context.CartItems.RemoveRange(dbCart);
                HttpContext.Session.Remove(CartSessionKey);

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                TempData["OrderSuccess"] = $"Đặt hàng thành công! Bạn được tích lũy thêm +{earnedVip:N0} điểm VIP.";
                return RedirectToAction("Invoice", new { id = order.OrderId });
            }
            catch
            {
                await transaction.RollbackAsync();
                TempData["CartError"] = "Có lỗi xảy ra trong quá trình xử lý giao dịch. Dữ liệu đã được hoàn tác an toàn.";
                return RedirectToAction("Index", "Cart");
            }
        }

        // 3. TRANG XUẤT HÓA ĐƠN ĐIỆN TỬ CHI TIẾT (UC_BH_01 - BƯỚC 8)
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
    }
}