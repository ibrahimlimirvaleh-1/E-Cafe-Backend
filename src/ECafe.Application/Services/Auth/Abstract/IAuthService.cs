using ECafe.Application.DTOs.Auth;

namespace ECafe.Application.Services.Auth.Abstract
{
    public interface IAuthService
    {
        public Task<AuthResponseDto> LoginAsync(LoginRequestDto request);
        public Task<AuthResponseDto> VerifyMfaAsync(MfaVerifyRequestDto request);

        public Task<AuthResponseDto> RegisterAsync(RegisterRequestDto request);

        public Task<AuthResponseDto> RefreshAsync(RefreshTokenRequestDto request);

        public Task LogoutAsync(LogoutRequestDto request);

        public Task LogoutSessionAsync(LogoutRequestDto request);

        public Task LogoutAllAsync();

    }
}
