using System;
using System.Collections.Generic;

namespace Database.Entities;

public partial class FindingLink
{
    public int Id { get; set; }

    public int FindingId { get; set; }

    public int RelatedFindingId { get; set; }

    public string Relationship { get; set; } = null!;

    public int? CreatedByUserId { get; set; }

    public DateTime? CreatedAt { get; set; }

    public virtual User? CreatedByUser { get; set; }

    public virtual Finding Finding { get; set; } = null!;

    public virtual Finding RelatedFinding { get; set; } = null!;
}
