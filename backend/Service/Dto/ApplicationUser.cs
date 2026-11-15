namespace Service.Dto;

public sealed record ApplicationUser(int Id, string DisplayName, string Role, bool IsActive);
