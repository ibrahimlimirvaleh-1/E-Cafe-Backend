namespace ECafe.Application.Services.Feedback;

public sealed record FeedbackActorContext(int UserId, int GlobalRole, string SelectedRole, string SelectedRestaurant);
