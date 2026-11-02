using System;
using System.Collections.Generic;

namespace BlurayStoreWeb.Models;

public partial class Brand
{
    public int BrandId { get; set; }

    public string BrandName { get; set; } = null!;

    public string BrandType { get; set; } = null!;

    public virtual ICollection<Product> Products { get; set; } = new List<Product>();
}
