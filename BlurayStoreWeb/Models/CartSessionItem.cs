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
        public string? PackagingType { get; set; }
        public bool IsPreOrder { get; set; }
        public decimal UnitPrice { get; set; }
        public int Quantity { get; set; }
        public int MaxStock { get; set; }

        public decimal LineTotal => UnitPrice * Quantity;
    }
}