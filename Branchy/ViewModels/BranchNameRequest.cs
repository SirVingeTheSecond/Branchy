namespace Branchy.ViewModels;

public record BranchNameRequest(string Title, string ActionLabel, string InitialName, string? ShownStartPoint, bool OffersSwitch);
