using System;
using System.Collections.Generic;

namespace BlurayStoreWeb.Models;

public partial class SystemAuditLog
{
    public long LogId { get; set; }

    public int? UserId { get; set; }

    public string ActionType { get; set; } = null!;

    public string TableName { get; set; } = null!;

    public string RecordId { get; set; } = null!;

    public string? OldValue { get; set; }

    public string? NewValue { get; set; }

    public DateTime CreatedAt { get; set; }

    public virtual User? User { get; set; }
}
