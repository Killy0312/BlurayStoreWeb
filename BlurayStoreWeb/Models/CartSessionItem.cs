namespace BlurayStoreWeb.Models
{
    public class CartSessionItem
    {
        public int ProductId { get; set; }
        public string Sku { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string ProductType { get; set; } = "Disc";
        public string BrandName { get; set; } = string.Empty;
        public string? ImageUrl { get; set; }
        public string? Resolution { get; set; }
        public string? SelectedFormat { get; set; }
        public string? PackagingType { get; set; }
        public bool IsPreOrder { get; set; }
        public decimal UnitPrice { get; set; }
        public int Quantity { get; set; }
        public int MaxStock { get; set; }

        public decimal LineTotal => UnitPrice * Quantity;

        public static string NormalizeFormat(string? selectedFormat, string? baseResolution)
        {
            // Phim chỉ có bản phát hành 1080p thì tuyệt đối không cho chọn 4K UHD
            if (baseResolution == "1080p")
                return "1080p";

            if (selectedFormat == "1080p" || selectedFormat == "4K UHD")
                return selectedFormat;

            return "4K UHD";
        }

        public static decimal CalculateFormatPrice(decimal basePrice, string? baseResolution, string? selectedFormat)
        {
            // Nếu phim chỉ có bản 1080p thì giữ nguyên giá gốc trong SQL Server
            if (baseResolution == "1080p")
                return basePrice;

            string target = NormalizeFormat(selectedFormat, baseResolution);
            if (target == "1080p")
                return Math.Round((basePrice * 0.75m) / 10000m, 0) * 10000m;

            return basePrice;
        }

        public static string GetFormatLabel(string? format) => format switch
        {
            "4K UHD" => "4K Ultra HD",
            "1080p" => "Blu-ray 1080p",
            _ => format ?? ""
        };
    }
}