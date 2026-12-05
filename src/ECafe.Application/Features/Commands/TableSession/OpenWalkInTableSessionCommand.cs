using ECafe.Application.DTOs.TableSession;
using ECafe.Application.Services.TableSessions.Abstract;
using MediatR;

namespace ECafe.Application.Features.Commands.TableSession;

public sealed record OpenWalkInTableSessionCommand(int RestaurantId, OpenWalkInTableSessionRequest Body) : IRequest<WaiterTableSessionResponse>;
public sealed class OpenWalkInTableSessionCommandHandler(IWalkInTableSessionService service)
    : IRequestHandler<OpenWalkInTableSessionCommand, WaiterTableSessionResponse>
{
    public Task<WaiterTableSessionResponse> Handle(OpenWalkInTableSessionCommand request, CancellationToken cancellationToken)
        => service.OpenAsync(request.RestaurantId, request.Body, cancellationToken);
}
