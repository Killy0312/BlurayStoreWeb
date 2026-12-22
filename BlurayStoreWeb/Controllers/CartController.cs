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

        // Hiển thị trang Giỏ hàng
        public async Task<IActionResult> Index()
        {
            var cart = GetCartFromSession();

            foreach (var item in cart)
            {
                var product = await _context.Products
                    .Include(p => p.DiscSpecification)
                    .AsNoTracking()
                    .FirstOrDefaultAsync(p => p.ProductId == item.ProductId);

                if (product != null)
                {
                    item.MaxStock = product.StockQuantity;
                    if (product.ProductType == "Disc")
                    {
                //Tính toán giá tiền theo đơn hàng,sản phẩm
                        item.SelectedFormat = CartSessionItem.NormalizeFormat(item.SelectedFormat, product.DiscSpecification?.Resolution);
                        item.UnitPrice = CartSessionItem.CalculateFormatPrice(
                            product.Price,
                            product.DiscSpecification?.Resolution,
                            item.SelectedFormat);
                    }
                    else
                    {
                        item.UnitPrice = product.Price;
                    }
                }
            }
            await SaveCartAsync(cart);
            //Bắt buộc có tài khoản,check tài khoản
            ViewBag.IsLoggedIn = HttpContext.Session.GetInt32("UserId") != null;
            return View(cart);
        }

        // Thêm sản phẩm vào giỏ hàng (nhận định dạng Blu-ray 1080p hoặc 4K UHD)
        public async Task<IActionResult> Add(int productId, int quantity = 1, string? selectedFormat = null)
        {
            //Không được dưới 1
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

            string? chosenFormat = product.ProductType == "Disc"
                ? CartSessionItem.NormalizeFormat(selectedFormat, product.DiscSpecification?.Resolution)
                : null;

            decimal unitPrice = product.ProductType == "Disc"
                ? CartSessionItem.CalculateFormatPrice(product.Price, product.DiscSpecification?.Resolution, chosenFormat)
                : product.Price;

            var cart = GetCartFromSession();
            var existingItem = cart.FirstOrDefault(c => c.ProductId == productId);

            if (existingItem != null)
            {
                //Kiểm tra sản phẩm đặt có lơn hơn tồn kho
                int newQty = existingItem.Quantity + quantity;
                existingItem.Quantity = newQty > product.StockQuantity ? product.StockQuantity : newQty;
                existingItem.MaxStock = product.StockQuantity;
                if (!string.IsNullOrEmpty(chosenFormat))
                {
                    existingItem.SelectedFormat = chosenFormat;
                    existingItem.UnitPrice = unitPrice;
                }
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
                    SelectedFormat = chosenFormat,
                    PackagingType = product.DiscSpecification?.PackagingType,
                    IsPreOrder = product.IsPreOrder,
                    UnitPrice = unitPrice,
                    Quantity = quantity > product.StockQuantity ? product.StockQuantity : quantity,
                    MaxStock = product.StockQuantity
                });
            }

            await SaveCartAsync(cart);
            string formatNote = !string.IsNullOrEmpty(chosenFormat)
                ? $" [Bản {CartSessionItem.GetFormatLabel(chosenFormat)}]"
                : "";
            TempData["CartSuccess"] = $"Đã thêm \"{product.ProductName}\"{formatNote} vào giỏ hàng!";

            return RedirectBack();
        }

        // Cập nhật số lượng sản phẩm qua AJAX
        [HttpPost]
        public async Task<IActionResult> UpdateQuantity(int productId, int quantity)
        {
            var cart = GetCartFromSession();
            var item = cart.FirstOrDefault(c => c.ProductId == productId);

            if (item == null)
                return Json(new { success = false, message = "Không tìm thấy sản phẩm trong giỏ." });

            if (quantity < 0) quantity = 0;
            //Chặn không cho đặt nhiều hơn tồn kho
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

        // Xóa sản phẩm khỏi giỏ hàng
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