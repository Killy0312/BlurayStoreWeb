using System.Diagnostics;
using BlurayStoreWeb.Data;
using BlurayStoreWeb.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BlurayStoreWeb.Controllers
{
    public class HomeController : Controller
    {
        private readonly BlurayStoreDbContext _context;

        public HomeController(BlurayStoreDbContext context)
        {
            _context = context;
        }

        // Trang chủ & Bộ lọc thông số (Đã bỏ lọc Mã vùng theo yêu cầu)
        public async Task<IActionResult> Index(
            string? search,
            string? productType,
            string? resolution,
            string? audioFormat,
            string? packagingType,
            int? brandId)
        {
            var query = _context.Products
                .Include(p => p.Brand)
                .Include(p => p.DiscSpecification)
                .Include(p => p.PlayerSpecification)
                .AsNoTracking()
                .AsQueryable();

            // 1. Tìm kiếm từ khóa
            if (!string.IsNullOrWhiteSpace(search))
            {
                string keyword = search.Trim();
                query = query.Where(p =>
                    p.ProductName.Contains(keyword) ||
                    p.Sku.Contains(keyword) ||
                    (p.DiscSpecification != null && (
                        (p.DiscSpecification.Director != null && p.DiscSpecification.Director.Contains(keyword)) ||
                        (p.DiscSpecification.CastMembers != null && p.DiscSpecification.CastMembers.Contains(keyword))
                    )));
            }

            // 2. Lọc theo Loại sản phẩm (Disc / Player)
            if (!string.IsNullOrWhiteSpace(productType))
                query = query.Where(p => p.ProductType == productType);

            // 3. Lọc theo Độ phân giải (4K UHD / 1080p)
            if (!string.IsNullOrWhiteSpace(resolution))
                query = query.Where(p => p.DiscSpecification != null && p.DiscSpecification.Resolution == resolution);

            // 4. Lọc theo Chuẩn âm thanh (Dolby Atmos, DTS:X, DTS-HD MA)
            if (!string.IsNullOrWhiteSpace(audioFormat))
                query = query.Where(p =>
                    (p.DiscSpecification != null && p.DiscSpecification.AudioFormat.Contains(audioFormat)) ||
                    (p.PlayerSpecification != null && p.PlayerSpecification.SupportedAudioFormats.Contains(audioFormat)));

            // 5. Lọc theo Định dạng vỏ đĩa (Steelbook, Boxset, Collector's Edition, Standard)
            if (!string.IsNullOrWhiteSpace(packagingType))
                query = query.Where(p => p.DiscSpecification != null && p.DiscSpecification.PackagingType == packagingType);

            // 6. Lọc theo Thương hiệu / Studio
            if (brandId.HasValue)
                query = query.Where(p => p.BrandId == brandId.Value);

            ViewBag.Brands = await _context.Brands.AsNoTracking().ToListAsync();
            ViewBag.CurrentSearch = search;
            ViewBag.CurrentType = productType;
            ViewBag.CurrentResolution = resolution;
            ViewBag.CurrentAudio = audioFormat;
            ViewBag.CurrentPackaging = packagingType;
            ViewBag.CurrentBrand = brandId;

            var products = await query.OrderByDescending(p => p.CreatedAt).ToListAsync();
            return View(products);
        }

        public IActionResult Privacy()
        {
            return View();
        }

        // Trang Thông tin Cửa hàng & Tiêu chuẩn 4K UHD
        public IActionResult About()
        {
            return View();
        }

        // Trang Liên hệ & Tư vấn Kỹ thuật (GET)
        [HttpGet]
        public IActionResult Contact()
        {
            return View();
        }

        // Xử lý gửi biểu mẫu Liên hệ (POST)
        [HttpPost]
        public IActionResult Contact(string fullName, string email, string phone, string subject, string message)
        {
            TempData["ContactSuccess"] = $"Cảm ơn {fullName}! Yêu cầu tư vấn về \"{subject}\" đã được hệ thống ghi nhận. Bộ phận kỹ thuật sẽ phản hồi qua email {email} trong vòng 24 giờ.";
            return RedirectToAction("Contact");
        }

        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Error()
        {
            return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
        }
    }
}