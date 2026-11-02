using System;
using System.Collections.Generic;

namespace BlurayStoreWeb.Models;

public partial class DiscSpecification
{
    public int ProductId { get; set; }

    public string Resolution { get; set; } = null!;

    public string? Hdrformat { get; set; }

    public string AudioFormat { get; set; } = null!;

    public string RegionCode { get; set; } = null!;

    public string PackagingType { get; set; } = null!;

    public string? Director { get; set; }

    public string? CastMembers { get; set; }

    public string? Subtitles { get; set; }

    public virtual Product Product { get; set; } = null!;
}
