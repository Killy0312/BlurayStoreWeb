using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http;

namespace BlurayStoreWeb.Models;

// Dữ liệu form "Thêm sản phẩm mới" của nhân viên kho / admin
public class CreateProductViewModel
{
    [Required(ErrorMessage = "Vui lòng nhập tên sản phẩm.")]
    [StringLength(200, ErrorMessage = "Tên sản phẩm tối đa 200 ký tự.")]
    public string ProductName { get; set; } = "";

    // Để trống thì hệ thống tự sinh mã SKU
    [StringLength(50, ErrorMessage = "SKU tối đa 50 ký tự.")]
    public string? Sku { get; set; }

    [Required(ErrorMessage = "Vui lòng chọn loại sản phẩm.")]
    public string ProductType { get; set; } = "Disc";

    [Range(1, int.MaxValue, ErrorMessage = "Vui lòng chọn thương hiệu.")]
    public int BrandId { get; set; }

    [Range(1000, 1000000000, ErrorMessage = "Giá bán phải từ 1.000 đ trở lên.")]
    public decimal Price { get; set; }

    [Range(0, 100000, ErrorMessage = "Ngưỡng cảnh báo tồn kho không hợp lệ.")]
    public int MinStockAlert { get; set; } = 5;

    public bool IsPreOrder { get; set; }

    public DateTime? ReleaseDate { get; set; }

    [StringLength(2000, ErrorMessage = "Mô tả tối đa 2000 ký tự.")]
    public string? Description { get; set; }

    // Dán link ảnh (tùy chọn). Nếu có tải file lên thì file được ưu tiên.
    public string? ImageUrl { get; set; }

    public IFormFile? ImageFile { get; set; }

    // ----- Thông số kỹ thuật: đĩa phim (ProductType = Disc) -----
    public string? Resolution { get; set; } = "1080p";      // "4K UHD" hoặc "1080p"
    public string? AudioFormat { get; set; }                // VD: DTS-HD MA 5.1
    public string? PackagingType { get; set; } = "Standard"; // Standard / Steelbook / Boxset / Collector's Edition
    public string? HdrFormat { get; set; }
    public string? Director { get; set; }
    public string? CastMembers { get; set; }
    public string? Subtitles { get; set; }

    // ----- Thông số kỹ thuật: đầu phát (ProductType = Player) -----
    public bool Supports4KUhd { get; set; }
    public string? SupportedAudioFormats { get; set; }
    public string? ConnectionPorts { get; set; }

    // ----- Nhập kho ban đầu (tùy chọn): số lượng > 0 thì tự lập phiếu nhập kho -----
    [Range(0, 100000, ErrorMessage = "Số lượng nhập không hợp lệ.")]
    public int InitialQuantity { get; set; }

    [Range(0, 1000000000, ErrorMessage = "Đơn giá nhập không hợp lệ.")]
    public decimal ImportCost { get; set; }

    [StringLength(200, ErrorMessage = "Tên nhà cung cấp tối đa 200 ký tự.")]
    public string? SupplierName { get; set; }
}