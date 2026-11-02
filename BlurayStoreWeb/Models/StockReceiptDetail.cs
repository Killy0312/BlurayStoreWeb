using System;
using System.Collections.Generic;

namespace BlurayStoreWeb.Models;

public partial class StockReceiptDetail
{
    public int ReceiptDetailId { get; set; }

    public int ReceiptId { get; set; }

    public int ProductId { get; set; }

    public int Quantity { get; set; }

    public decimal ImportCost { get; set; }

    public virtual Product Product { get; set; } = null!;

    public virtual StockReceipt Receipt { get; set; } = null!;
}
