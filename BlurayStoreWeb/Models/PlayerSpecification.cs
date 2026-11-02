using System;
using System.Collections.Generic;

namespace BlurayStoreWeb.Models;

public partial class PlayerSpecification
{
    public int ProductId { get; set; }

    public bool Supports4Kuhd { get; set; }

    public string SupportedRegions { get; set; } = null!;

    public string SupportedAudioFormats { get; set; } = null!;

    public string ConnectionPorts { get; set; } = null!;

    public virtual Product Product { get; set; } = null!;
}
