namespace Branchy.ViewModels;

public record BranchNameRequest(string Title, string Action, string InitialName, string? StartPoint, bool OffersSwitch);
