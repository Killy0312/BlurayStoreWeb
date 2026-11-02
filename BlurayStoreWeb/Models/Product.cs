using System;
using System.Collections.Generic;

namespace BlurayStoreWeb.Models;

public partial class Product
{
    public int ProductId { get; set; }

    public string Sku { get; set; } = null!;

    public string ProductName { get; set; } = null!;

    public string ProductType { get; set; } = null!;

    public int BrandId { get; set; }

    public decimal Price { get; set; }

    public decimal AverageCost { get; set; }

    public int StockQuantity { get; set; }

    public int MinStockAlert { get; set; }

    public bool IsPreOrder { get; set; }

    public DateOnly? ReleaseDate { get; set; }

    public string? ImageUrl { get; set; }

    public string? Description { get; set; }

    public DateTime CreatedAt { get; set; }

    public virtual Brand Brand { get; set; } = null!;

    public virtual ICollection<CartItem> CartItems { get; set; } = new List<CartItem>();

    public virtual DiscSpecification? DiscSpecification { get; set; }

    public virtual ICollection<OrderDetail> OrderDetails { get; set; } = new List<OrderDetail>();

    public virtual PlayerSpecification? PlayerSpecification { get; set; }

    public virtual ICollection<StockReceiptDetail> StockReceiptDetails { get; set; } = new List<StockReceiptDetail>();
}
