using System;
using System.Collections.Generic;

namespace Database.Entities;

public partial class Asset
{
    public int Id { get; set; }

    public string Name { get; set; } = null!;

    public string? Component { get; set; }

    public string? Description { get; set; }

    public virtual ICollection<Finding> Findings { get; set; } = new List<Finding>();
}
