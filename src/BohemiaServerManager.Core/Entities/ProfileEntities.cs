using BohemiaServerManager.Core.Enums;

namespace BohemiaServerManager.Core.Entities;

public sealed class ServerProfile : BaseEntity
{
    public string Name { get; set; } = "";
    public ProfileKind Kind { get; set; }
    public string Description { get; set; } = "";
    public string DataJson { get; set; } = "{}";
    public ICollection<ServerProfileRevision> Revisions { get; set; } = [];
}

public sealed class ServerProfileRevision : BaseEntity
{
    public Guid ServerProfileId { get; set; }
    public ServerProfile? ServerProfile { get; set; }
    public int RevisionNumber { get; set; }
    public string DataJson { get; set; } = "{}";
    public string ChangeSummary { get; set; } = "";
    public string? CreatedByUserId { get; set; }
}
