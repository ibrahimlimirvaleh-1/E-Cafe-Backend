namespace ECafe.Infrastructure.Services.Campaigns;

public sealed record CampaignEmailMessage(string To, string Subject, string Body);
