using System;
using System.Collections.Generic;

namespace BlurayStoreWeb.Models;

public partial class StockReceipt
{
    public int ReceiptId { get; set; }

    public string ReceiptCode { get; set; } = null!;

    public int WarehouseStaffId { get; set; }

    public string SupplierName { get; set; } = null!;

    public decimal TotalCost { get; set; }

    public DateTime CreatedAt { get; set; }

    public virtual ICollection<StockReceiptDetail> StockReceiptDetails { get; set; } = new List<StockReceiptDetail>();

    public virtual User WarehouseStaff { get; set; } = null!;
}
