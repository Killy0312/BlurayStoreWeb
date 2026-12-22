using BlurayStoreWeb.Data;
using BlurayStoreWeb.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BlurayStoreWeb.Controllers
{
    public class ProductsController : Controller
    {
        private readonly BlurayStoreDbContext _context;

        public ProductsController(BlurayStoreDbContext context)
        {
            _context = context;
        }

        // 1. TRANG DANH SÁCH SẢN PHẨM & BỘ LỌC SIDEBAR (FR-02, NFR-01)
        public async Task<IActionResult> Index(
            string? search,
            string? productType,
            string? resolution,
            string? audioFormat,
            string? packagingType,
            int? brandId,
            bool onlyInStock = false,
            bool onlyPreOrder = false,
            string sortOrder = "newest")
        {
            var query = _context.Products
                .Include(p => p.Brand)
                .Include(p => p.DiscSpecification)
                .Include(p => p.PlayerSpecification)
                .AsNoTracking()
                .AsQueryable();

            // Lọc theo từ khóa (Tên phim/đầu phát, SKU, Đạo diễn, Diễn viên)
            if (!string.IsNullOrWhiteSpace(search))
            {
                string kw = search.Trim();
                query = query.Where(p =>
                    p.ProductName.Contains(kw) ||
                    p.Sku.Contains(kw) ||
                    (p.DiscSpecification != null && (
                        (p.DiscSpecification.Director != null && p.DiscSpecification.Director.Contains(kw)) ||
                        (p.DiscSpecification.CastMembers != null && p.DiscSpecification.CastMembers.Contains(kw))
                    )));
            }

            // Lọc theo Loại sản phẩm (Disc / Player)
            if (!string.IsNullOrWhiteSpace(productType))
                query = query.Where(p => p.ProductType == productType);

            // Lọc theo Độ phân giải (4K UHD / 1080p)
            if (!string.IsNullOrWhiteSpace(resolution))
                query = query.Where(p => p.DiscSpecification != null && p.DiscSpecification.Resolution == resolution);

            // Lọc theo Chuẩn âm thanh (Dolby Atmos, DTS:X, DTS-HD MA)
            if (!string.IsNullOrWhiteSpace(audioFormat))
                query = query.Where(p =>
                    (p.DiscSpecification != null && p.DiscSpecification.AudioFormat.Contains(audioFormat)) ||
                    (p.PlayerSpecification != null && p.PlayerSpecification.SupportedAudioFormats.Contains(audioFormat)));

            // Lọc theo Định dạng vỏ (Steelbook, Boxset, Collector's Edition, Standard)
            if (!string.IsNullOrWhiteSpace(packagingType))
                query = query.Where(p => p.DiscSpecification != null && p.DiscSpecification.PackagingType == packagingType);

            // Lọc theo Thương hiệu / Studio
            if (brandId.HasValue)
                query = query.Where(p => p.BrandId == brandId.Value);

            // Lọc tình trạng kho & Pre-order
            if (onlyInStock)
                query = query.Where(p => p.StockQuantity > 0);

            if (onlyPreOrder)
                query = query.Where(p => p.IsPreOrder);

            // Sắp xếp kết quả
            query = sortOrder switch
            {
                "price_asc" => query.OrderBy(p => p.Price),
                "price_desc" => query.OrderByDescending(p => p.Price),
                "name_asc" => query.OrderBy(p => p.ProductName),
                _ => query.OrderByDescending(p => p.CreatedAt)
            };

            ViewBag.Brands = await _context.Brands.AsNoTracking().ToListAsync();
            ViewBag.CurrentSearch = search;
            ViewBag.CurrentType = productType;
            ViewBag.CurrentResolution = resolution;
            ViewBag.CurrentAudio = audioFormat;
            ViewBag.CurrentPackaging = packagingType;
            ViewBag.CurrentBrand = brandId;
            ViewBag.OnlyInStock = onlyInStock;
            ViewBag.OnlyPreOrder = onlyPreOrder;
            ViewBag.SortOrder = sortOrder;

            var products = await query.ToListAsync();
            return View(products);
        }

        // 1b. TÌM KIẾM GỢI Ý TỨC THỜI KHI GÕ CHỮ (LIVE SEARCH / AUTOCOMPLETE)
        [HttpGet]
        public async Task<IActionResult> LiveSearch(string? q, string? productType)
        {
            if (string.IsNullOrWhiteSpace(q))
                return Json(new List<object>());

            string kw = q.Trim();

            var query = _context.Products
                .Include(p => p.DiscSpecification)
                .AsNoTracking()
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(productType))
                query = query.Where(p => p.ProductType == productType);

            var results = await query
                .Where(p =>
                    p.ProductName.Contains(kw) ||
                    p.Sku.Contains(kw) ||
                    (p.DiscSpecification != null && (
                        (p.DiscSpecification.Director != null && p.DiscSpecification.Director.Contains(kw)) ||
                        (p.DiscSpecification.CastMembers != null && p.DiscSpecification.CastMembers.Contains(kw))
                    )))
                .OrderByDescending(p => p.StockQuantity > 0)
                .ThenBy(p => p.ProductName)
                .Take(6)
                .Select(p => new
                {
                    productId = p.ProductId,
                    productName = p.ProductName,
                    sku = p.Sku,
                    price = p.Price,
                    imageUrl = string.IsNullOrEmpty(p.ImageUrl) ? "/images/posters/no-image.jpg" : p.ImageUrl,
                    formatBadge = p.ProductType == "Disc"
                        ? (p.DiscSpecification != null ? p.DiscSpecification.Resolution : "Blu-ray")
                        : "4K Player",
                    inStock = p.StockQuantity > 0
                })
                .ToListAsync();

            return Json(results);
        }

        // 2. TRANG CHI TIẾT SẢN PHẨM & GỢI Ý COMBO TƯƠNG THÍCH (FR-03, UC_BH_01)
        public async Task<IActionResult> Details(int? id)
        {
            if (id == null) return NotFound();

            var product = await _context.Products
                .Include(p => p.Brand)
                .Include(p => p.DiscSpecification)
                .Include(p => p.PlayerSpecification)
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.ProductId == id);

            if (product == null) return NotFound();

            // Gợi ý mua kèm Combo (Nếu xem Đĩa 4K -> Gợi ý Đầu phát 4K; Nếu xem Đầu phát -> Gợi ý Đĩa 4K)
            Product? comboSuggestion = null;
            if (product.ProductType == "Disc")
            {
                comboSuggestion = await _context.Products
                    .Include(p => p.Brand)
                    .AsNoTracking()
                    .FirstOrDefaultAsync(p => p.ProductType == "Player" && p.StockQuantity > 0);
            }
            else
            {
                comboSuggestion = await _context.Products
                    .Include(p => p.Brand)
                    .Include(p => p.DiscSpecification)
                    .AsNoTracking()
                    .FirstOrDefaultAsync(p => p.ProductType == "Disc" && p.StockQuantity > 0);
            }

            // Lấy 4 sản phẩm liên quan khác
            var relatedProducts = await _context.Products
                .Include(p => p.Brand)
                .Include(p => p.DiscSpecification)
                .AsNoTracking()
                .Where(p => p.ProductId != product.ProductId)
                .OrderByDescending(p => p.BrandId == product.BrandId)
                .ThenByDescending(p => p.CreatedAt)
                .Take(4)
                .ToListAsync();

            ViewBag.ComboSuggestion = comboSuggestion;
            ViewBag.RelatedProducts = relatedProducts;

            return View(product);
        }
    }
}