using BlurayStoreWeb.Data;
using BlurayStoreWeb.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BlurayStoreWeb.Controllers
{
    public class WarehouseController : Controller
    {
        private readonly BlurayStoreDbContext _context;
        private readonly IWebHostEnvironment _env;

        private static readonly string[] AllowedImageExtensions = { ".jpg", ".jpeg", ".png", ".webp" };
        private static readonly string[] AllowedPackagingTypes = { "Standard", "Steelbook", "Boxset", "Collector's Edition" };
        private const long MaxImageBytes = 5 * 1024 * 1024; // 5 MB

        public WarehouseController(BlurayStoreDbContext context, IWebHostEnvironment env)
        {
            _context = context;
            _env = env;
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

        private async Task LoadBrandsAsync()
        {
            ViewBag.Brands = await _context.Brands
                .AsNoTracking()
                .OrderBy(b => b.BrandName)
                .ToListAsync();
        }

        // Link ảnh hợp lệ: đường dẫn nội bộ (/images/...) hoặc http/https
        private static bool IsValidImageUrl(string url)
        {
            if (url.StartsWith("/") && !url.StartsWith("//")) return true;
            return Uri.TryCreate(url, UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
        }

        private static string? NullIfBlank(string? text)
            => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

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

        // 2B. MỞ FORM THÊM SẢN PHẨM MỚI VÀO DANH MỤC
        [HttpGet]
        public async Task<IActionResult> CreateProduct()
        {
            if (!IsWarehouseOrAdmin()) return AccessDeniedRedirect();

            await LoadBrandsAsync();
            return View(new CreateProductViewModel());
        }

        // 2C. LƯU SẢN PHẨM MỚI (có thể nhập kho ban đầu ngay: tự lập phiếu nhập + cập nhật tồn kho + giá vốn trong 1 transaction)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateProduct(CreateProductViewModel model)
        {
            if (!IsWarehouseOrAdmin()) return AccessDeniedRedirect();

            string productName = (model.ProductName ?? "").Trim();
            string sku = (model.Sku ?? "").Trim().ToUpperInvariant();
            string imageUrl = (model.ImageUrl ?? "").Trim();
            string imageExt = "";

            if (model.ProductType != "Disc" && model.ProductType != "Player")
                ModelState.AddModelError(nameof(model.ProductType), "Loại sản phẩm không hợp lệ.");

            if (sku.Length > 0 && await _context.Products.AnyAsync(p => p.Sku == sku))
                ModelState.AddModelError(nameof(model.Sku), $"SKU [{sku}] đã tồn tại. Hãy nhập mã khác hoặc để trống để hệ thống tự tạo.");

            if (model.BrandId > 0 && !await _context.Brands.AnyAsync(b => b.BrandId == model.BrandId))
                ModelState.AddModelError(nameof(model.BrandId), "Thương hiệu đã chọn không tồn tại.");

            if (model.ImageFile is { Length: > 0 })
            {
                imageExt = Path.GetExtension(model.ImageFile.FileName).ToLowerInvariant();
                if (!AllowedImageExtensions.Contains(imageExt))
                    ModelState.AddModelError(nameof(model.ImageFile), "Chỉ nhận ảnh định dạng .jpg, .jpeg, .png hoặc .webp.");
                else if (model.ImageFile.Length > MaxImageBytes)
                    ModelState.AddModelError(nameof(model.ImageFile), "Ảnh quá lớn. Vui lòng chọn ảnh tối đa 5 MB.");
            }
            else if (imageUrl.Length > 0 && !IsValidImageUrl(imageUrl))
            {
                ModelState.AddModelError(nameof(model.ImageUrl), "Link ảnh phải bắt đầu bằng http://, https:// hoặc /.");
            }

            // Thông số kỹ thuật theo loại sản phẩm (để hiện badge ở danh mục và bảng thông số ở trang chi tiết)
            if (model.ProductType == "Disc")
            {
                if (model.Resolution != "4K UHD" && model.Resolution != "1080p")
                    ModelState.AddModelError(nameof(model.Resolution), "Vui lòng chọn độ phân giải.");
                if (string.IsNullOrWhiteSpace(model.AudioFormat))
                    ModelState.AddModelError(nameof(model.AudioFormat), "Vui lòng nhập chuẩn âm thanh (VD: DTS-HD MA 5.1).");
                if (model.PackagingType == null || !AllowedPackagingTypes.Contains(model.PackagingType))
                    ModelState.AddModelError(nameof(model.PackagingType), "Vui lòng chọn phiên bản bao bì.");
            }
            else if (model.ProductType == "Player")
            {
                if (string.IsNullOrWhiteSpace(model.SupportedAudioFormats))
                    ModelState.AddModelError(nameof(model.SupportedAudioFormats), "Vui lòng nhập chuẩn giải mã âm thanh được hỗ trợ.");
                if (string.IsNullOrWhiteSpace(model.ConnectionPorts))
                    ModelState.AddModelError(nameof(model.ConnectionPorts), "Vui lòng nhập các cổng kết nối.");
            }

            int initialQty = Math.Max(0, model.InitialQuantity);
            decimal importCost = model.ImportCost;
            string supplierName = (model.SupplierName ?? "").Trim();

            if (initialQty > 0)
            {
                if (supplierName.Length == 0)
                    ModelState.AddModelError(nameof(model.SupplierName), "Hãy nhập tên nhà cung cấp để lập phiếu nhập kho.");
                if (importCost <= 0)
                    ModelState.AddModelError(nameof(model.ImportCost), "Đơn giá nhập phải lớn hơn 0.");
            }

            if (!ModelState.IsValid)
            {
                await LoadBrandsAsync();
                return View(model);
            }

            if (sku.Length == 0)
                sku = $"CV-{DateTime.Now:yyMMddHHmmss}{Random.Shared.Next(10, 99)}";

            int staffId = HttpContext.Session.GetInt32("UserId")!.Value;
            string? savedFilePath = null;

            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                // Lưu file ảnh vào wwwroot/images/posters
                if (model.ImageFile is { Length: > 0 })
                {
                    string folder = Path.Combine(_env.WebRootPath, "images", "posters");
                    Directory.CreateDirectory(folder);

                    string fileName = $"{Guid.NewGuid():N}{imageExt}";
                    savedFilePath = Path.Combine(folder, fileName);

                    await using (var stream = new FileStream(savedFilePath, FileMode.Create))
                    {
                        await model.ImageFile.CopyToAsync(stream);
                    }

                    imageUrl = $"/images/posters/{fileName}";
                }

                var product = new Product
                {
                    Sku = sku,
                    ProductName = productName,
                    ProductType = model.ProductType,
                    BrandId = model.BrandId,
                    Price = model.Price,
                    // Hàng mới chưa có tồn cũ nên giá vốn bình quân = đúng giá nhập của lô đầu tiên
                    AverageCost = initialQty > 0 ? importCost : 0,
                    StockQuantity = initialQty,
                    MinStockAlert = model.MinStockAlert,
                    IsPreOrder = model.IsPreOrder,
                    ReleaseDate = model.ReleaseDate.HasValue ? DateOnly.FromDateTime(model.ReleaseDate.Value) : null,
                    ImageUrl = imageUrl.Length > 0 ? imageUrl : null,
                    Description = string.IsNullOrWhiteSpace(model.Description) ? null : model.Description.Trim(),
                    CreatedAt = DateTime.Now
                };

                // Gắn bản ghi thông số kỹ thuật: EF tự điền khóa ngoại khi lưu Product
                if (model.ProductType == "Disc")
                {
                    product.DiscSpecification = new DiscSpecification
                    {
                        Resolution = model.Resolution!,
                        AudioFormat = model.AudioFormat!.Trim(),
                        PackagingType = model.PackagingType!,
                        Hdrformat = NullIfBlank(model.HdrFormat),
                        Director = NullIfBlank(model.Director),
                        CastMembers = NullIfBlank(model.CastMembers),
                        Subtitles = (model.Subtitles ?? "").Trim()
                    };
                }
                else
                {
                    product.PlayerSpecification = new PlayerSpecification
                    {
                        Supports4Kuhd = model.Supports4KUhd,
                        SupportedAudioFormats = model.SupportedAudioFormats!.Trim(),
                        ConnectionPorts = model.ConnectionPorts!.Trim()
                    };
                }

                _context.Products.Add(product);
                await _context.SaveChangesAsync(); // lấy ProductId

                _context.SystemAuditLogs.Add(new SystemAuditLog
                {
                    UserId = staffId,
                    ActionType = "CreateProduct",
                    TableName = "Products",
                    RecordId = sku,
                    NewValue = $"{productName} | Giá bán: {model.Price:N0} đ",
                    CreatedAt = DateTime.Now
                });

                // Nhập kho ban đầu: lập phiếu nhập + chi tiết phiếu
                StockReceipt? receipt = null;
                if (initialQty > 0)
                {
                    receipt = new StockReceipt
                    {
                        ReceiptCode = $"PNK-{DateTime.Now:yyyyMMdd}-{Random.Shared.Next(1000, 9999)}",
                        WarehouseStaffId = staffId,
                        SupplierName = supplierName,
                        TotalCost = initialQty * importCost,
                        CreatedAt = DateTime.Now
                    };

                    _context.StockReceipts.Add(receipt);
                    await _context.SaveChangesAsync(); // lấy ReceiptId

                    _context.StockReceiptDetails.Add(new StockReceiptDetail
                    {
                        ReceiptId = receipt.ReceiptId,
                        ProductId = product.ProductId,
                        Quantity = initialQty,
                        ImportCost = importCost
                    });

                    _context.SystemAuditLogs.Add(new SystemAuditLog
                    {
                        UserId = staffId,
                        ActionType = "CreateStockReceipt",
                        TableName = "StockReceipts",
                        RecordId = receipt.ReceiptCode,
                        NewValue = $"NCC: {supplierName} | 1 mặt hàng | Tổng vốn: {receipt.TotalCost:N0} đ",
                        CreatedAt = DateTime.Now
                    });
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                if (receipt != null)
                {
                    TempData["WarehouseSuccess"] = $"Đã thêm [{productName}] (SKU {sku}) vào danh mục và nhập kho {initialQty} sản phẩm (phiếu {receipt.ReceiptCode}, tổng giá trị {receipt.TotalCost:N0} đ).";
                    return RedirectToAction("Index");
                }

                TempData["WarehouseSuccess"] = $"Đã thêm sản phẩm [{productName}] (SKU {sku}) vào danh mục. Tồn kho đang là 0, hãy lập phiếu nhập để thêm hàng.";
                return RedirectToAction("CreateReceipt", new { productId = product.ProductId });
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();

                // Lưu DB lỗi thì xóa file ảnh vừa ghi để không để lại file mồ côi
                if (savedFilePath != null && System.IO.File.Exists(savedFilePath))
                    System.IO.File.Delete(savedFilePath);

                string err = ex.InnerException?.Message ?? ex.Message;
                ModelState.AddModelError("", $"Không thể lưu sản phẩm: {err}");

                await LoadBrandsAsync();
                return View(model);
            }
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