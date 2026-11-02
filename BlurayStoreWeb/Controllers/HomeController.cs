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

        // Trang chủ kết hợp Bộ lọc thông số kỹ thuật chuyên sâu (FR-02)
        public async Task<IActionResult> Index(
            string? search,
            string? productType,
            string? resolution,
            string? audioFormat,
            string? regionCode,
            string? packagingType,
            int? brandId)
        {
            var query = _context.Products
                .Include(p => p.Brand)
                .Include(p => p.DiscSpecification)
                .Include(p => p.PlayerSpecification)
                .AsNoTracking()
                .AsQueryable();

            // 1. Tìm kiếm theo tên phim/đầu phát, mã SKU, đạo diễn hoặc diễn viên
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

            // 2. Lọc theo loại sản phẩm (Disc / Player)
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

            // 5. Lọc theo Mã vùng (Region A, Region B, Region Free)
            if (!string.IsNullOrWhiteSpace(regionCode))
                query = query.Where(p =>
                    (p.DiscSpecification != null && p.DiscSpecification.RegionCode == regionCode) ||
                    (p.PlayerSpecification != null && p.PlayerSpecification.SupportedRegions.Contains(regionCode)));

            // 6. Lọc theo Định dạng vỏ đĩa (Steelbook, Boxset, Collector's Edition, Standard)
            if (!string.IsNullOrWhiteSpace(packagingType))
                query = query.Where(p => p.DiscSpecification != null && p.DiscSpecification.PackagingType == packagingType);

            // 7. Lọc theo Hãng phát hành / Thương hiệu
            if (brandId.HasValue)
                query = query.Where(p => p.BrandId == brandId.Value);

            ViewBag.Brands = await _context.Brands.AsNoTracking().ToListAsync();
            ViewBag.CurrentSearch = search;
            ViewBag.CurrentType = productType;
            ViewBag.CurrentResolution = resolution;
            ViewBag.CurrentAudio = audioFormat;
            ViewBag.CurrentRegion = regionCode;
            ViewBag.CurrentPackaging = packagingType;
            ViewBag.CurrentBrand = brandId;

            var products = await query.OrderByDescending(p => p.CreatedAt).ToListAsync();
            return View(products);
        }

        public IActionResult Privacy()
        {
            return View();
        }

        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Error()
        {
            return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
        }
    }
}