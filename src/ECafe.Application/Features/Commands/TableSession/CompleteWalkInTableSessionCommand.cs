using ECafe.Application.DTOs.TableSession;
using ECafe.Application.Services.TableSessions.Abstract;
using MediatR;

namespace ECafe.Application.Features.Commands.TableSession;

public sealed record CompleteWalkInTableSessionCommand(int RestaurantId, int TableSessionId) : IRequest<WaiterTableSessionResponse>;
public sealed class CompleteWalkInTableSessionCommandHandler(IWalkInTableSessionService service)
    : IRequestHandler<CompleteWalkInTableSessionCommand, WaiterTableSessionResponse>
{
    public Task<WaiterTableSessionResponse> Handle(CompleteWalkInTableSessionCommand request, CancellationToken cancellationToken)
        => service.CompleteAsync(request.RestaurantId, request.TableSessionId, cancellationToken);
}
