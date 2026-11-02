using System;
using System.Collections.Generic;

namespace BlurayStoreWeb.Models;

public partial class Coupon
{
    public int CouponId { get; set; }

    public string CouponCode { get; set; } = null!;

    public decimal DiscountAmount { get; set; }

    public decimal MinOrderValue { get; set; }

    public DateTime ExpiryDate { get; set; }

    public bool IsActive { get; set; }
}
