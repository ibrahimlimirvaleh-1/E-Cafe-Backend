namespace ECafe.Application.DTOs.TableSession;

public sealed record OpenWalkInTableSessionRequest(Guid RequestId, int TableId, int PeopleCount,
    DateTimeOffset ExpectedMustVacateAt, bool CustomerConsent = false);
