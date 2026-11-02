using System;
using System.Collections.Generic;

namespace BlurayStoreWeb.Models;

public partial class Order
{
    public int OrderId { get; set; }

    public string OrderCode { get; set; } = null!;

    public int UserId { get; set; }

    public string ShippingAddress { get; set; } = null!;

    public string ContactPhone { get; set; } = null!;

    public string ShippingCarrier { get; set; } = null!;

    public decimal SubTotal { get; set; }

    public decimal VatAmount { get; set; }

    public decimal ShippingFee { get; set; }

    public decimal CouponDiscount { get; set; }

    public decimal VipPointsUsed { get; set; }

    public decimal TotalAmount { get; set; }

    public string PaymentMethod { get; set; } = null!;

    public string OrderStatus { get; set; } = null!;

    public string? TrackingNumber { get; set; }

    public DateTime CreatedAt { get; set; }

    public virtual ICollection<OrderDetail> OrderDetails { get; set; } = new List<OrderDetail>();

    public virtual User User { get; set; } = null!;
}
