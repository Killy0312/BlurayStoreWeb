using System.Text.Json;
using BlurayStoreWeb.Data;
using BlurayStoreWeb.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BlurayStoreWeb.Controllers
{
    public class CartController : Controller
    {
        private readonly BlurayStoreDbContext _context;
        private const string CartSessionKey = "BLURAY_CART";

        public CartController(BlurayStoreDbContext context)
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

        private async Task SaveCartAsync(List<CartSessionItem> cart)
        {
            HttpContext.Session.SetString(CartSessionKey, JsonSerializer.Serialize(cart));

            // Đồng bộ vào bảng CartItems trong SQL Server nếu khách đã đăng nhập
            var userId = HttpContext.Session.GetInt32("UserId");
            if (userId.HasValue)
            {
                var dbItems = await _context.CartItems.Where(c => c.UserId == userId.Value).ToListAsync();
                _context.CartItems.RemoveRange(dbItems);

                foreach (var item in cart.Where(c => c.Quantity > 0))
                {
                    _context.CartItems.Add(new CartItem
                    {
                        UserId = userId.Value,
                        ProductId = item.ProductId,
                        Quantity = item.Quantity,
                        UpdatedAt = DateTime.Now
                    });
                }
                await _context.SaveChangesAsync();
            }
        }

        // 1. HIỂN THỊ TRANG GIỎ HÀNG (FR-03)
        public async Task<IActionResult> Index()
        {
            var cart = GetCartFromSession();

            // Cập nhật lại tồn kho mới nhất từ CSDL
            foreach (var item in cart)
            {
                var product = await _context.Products.AsNoTracking().FirstOrDefaultAsync(p => p.ProductId == item.ProductId);
                if (product != null)
                {
                    item.MaxStock = product.StockQuantity;
                    item.UnitPrice = product.Price;
                }
            }
            await SaveCartAsync(cart);

            // Kiểm tra ràng buộc phần cứng: Có đĩa 4K UHD nhưng chưa có đầu phát 4K (SRS Mục 2.4 & FR-03)
            bool has4KDisc = cart.Any(c => c.ProductType == "Disc" && c.Resolution == "4K UHD" && c.Quantity > 0);
            bool hasPlayer = cart.Any(c => c.ProductType == "Player" && c.Quantity > 0);

            ViewBag.Show4KWarning = has4KDisc && !hasPlayer;
            if (has4KDisc && !hasPlayer)
            {
                ViewBag.SuggestedPlayer = await _context.Products
                    .Include(p => p.Brand)
                    .AsNoTracking()
                    .FirstOrDefaultAsync(p => p.ProductType == "Player" && p.StockQuantity > 0);
            }

            ViewBag.IsLoggedIn = HttpContext.Session.GetInt32("UserId") != null;
            return View(cart);
        }

        // 2. THÊM SẢN PHẨM VÀO GIỎ HÀNG & BẬT THÔNG BÁO
        public async Task<IActionResult> Add(int productId, int quantity = 1)
        {
            if (quantity < 1) quantity = 1;

            var product = await _context.Products
                .Include(p => p.Brand)
                .Include(p => p.DiscSpecification)
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.ProductId == productId);

            if (product == null || product.StockQuantity <= 0)
            {
                TempData["CartError"] = "Sản phẩm hiện đã hết hàng hoặc không tồn tại!";
                return RedirectBack();
            }

            var cart = GetCartFromSession();
            var existingItem = cart.FirstOrDefault(c => c.ProductId == productId);

            if (existingItem != null)
            {
                int newQty = existingItem.Quantity + quantity;
                existingItem.Quantity = newQty > product.StockQuantity ? product.StockQuantity : newQty;
                existingItem.MaxStock = product.StockQuantity;
            }
            else
            {
                cart.Add(new CartSessionItem
                {
                    ProductId = product.ProductId,
                    Sku = product.Sku,
                    ProductName = product.ProductName,
                    ProductType = product.ProductType,
                    BrandName = product.Brand.BrandName,
                    ImageUrl = product.ImageUrl,
                    Resolution = product.DiscSpecification?.Resolution,
                    PackagingType = product.DiscSpecification?.PackagingType,
                    IsPreOrder = product.IsPreOrder,
                    UnitPrice = product.Price,
                    Quantity = quantity > product.StockQuantity ? product.StockQuantity : quantity,
                    MaxStock = product.StockQuantity
                });
            }

            await SaveCartAsync(cart);
            TempData["CartSuccess"] = $"Đã thêm \"{product.ProductName}\" vào giỏ hàng!";

            return RedirectBack();
        }

        // 3. CẬP NHẬT SỐ LƯỢNG SẢN PHẨM (AJAX TÍNH TIỀN TỨC THỜI)
        [HttpPost]
        public async Task<IActionResult> UpdateQuantity(int productId, int quantity)
        {
            var cart = GetCartFromSession();
            var item = cart.FirstOrDefault(c => c.ProductId == productId);

            if (item == null)
                return Json(new { success = false, message = "Không tìm thấy sản phẩm trong giỏ." });

            if (quantity < 0) quantity = 0;
            if (quantity > item.MaxStock) quantity = item.MaxStock;

            item.Quantity = quantity;
            await SaveCartAsync(cart);

            decimal subTotal = cart.Sum(c => c.LineTotal);
            int totalQty = cart.Sum(c => c.Quantity);
            bool hasZeroQty = cart.Any(c => c.Quantity == 0);

            return Json(new
            {
                success = true,
                quantity = item.Quantity,
                lineTotal = item.LineTotal,
                subTotal = subTotal,
                totalQty = totalQty,
                hasZeroQty = hasZeroQty
            });
        }

        // 4. XÓA SẢN PHẨM KHỎI GIỎ HÀNG
        public async Task<IActionResult> Remove(int productId)
        {
            var cart = GetCartFromSession();
            var item = cart.FirstOrDefault(c => c.ProductId == productId);
            if (item != null)
            {
                cart.Remove(item);
                await SaveCartAsync(cart);
                TempData["CartSuccess"] = $"Đã xóa \"{item.ProductName}\" khỏi giỏ hàng.";
            }
            return RedirectToAction("Index");
        }

        private IActionResult RedirectBack()
        {
            string? referer = Request.Headers["Referer"].ToString();
            if (!string.IsNullOrEmpty(referer))
                return Redirect(referer);

            return RedirectToAction("Index", "Products");
        }
    }
}