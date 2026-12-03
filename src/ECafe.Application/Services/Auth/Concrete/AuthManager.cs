using AutoMapper;
using Microsoft.Net.Http.Headers;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Auth;
using ECafe.Application.Repositories.File;
using ECafe.Application.Repositories.User;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Application.Repository;
using ECafe.Application.Services;
using ECafe.Application.Services.Auth.Abstract;
using ECafe.Application.Services.Monitoring.Abstract;
using ECafe.Application.Services.MinIO.Abstracts;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using ECafe.Shared.Services.Jwt.Abstract;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using ECafe.Application.Common.Security;
using ECafe.Application.Common.Audit;
using ECafe.Application.Common.Http;

namespace ECafe.Application.Services.Auth.Concrete
{
    public class AuthManager : BaseManager, IAuthService
    {
        private readonly IUserRepository _userRepository;
        private readonly IUserRefreshTokenRepository _refreshTokenRepository;
        private readonly IJwtService _jwtService;
        private readonly IMinioService _minioService;
        private readonly IFileRepository _fileRepository;
        private readonly ILoginAttemptService _loginAttemptService;
        private readonly IEmailOutboxService _emailOutboxService;
        private readonly ICriticalEventReporter _criticalEventReporter;
        private readonly IApplicationDbTransactionFactory _transactionFactory;
        private readonly IUserSessionStateCache _userSessionStateCache;
        private readonly IMfaService _mfaService;
        public AuthManager(IHttpContextAccessor httpContextAccessor,
                           IMapper mapper,
                           IConfiguration configuration,
                           IUserRepository userRepository,
                           IUserRefreshTokenRepository refreshTokenRepository,
                           IJwtService jwtService,
                           IMinioService minioService,
                           IFileRepository fileRepository,
                           ILoginAttemptService loginAttemptService,
                           IEmailOutboxService emailOutboxService,
                           ICriticalEventReporter criticalEventReporter,
                           IApplicationDbTransactionFactory transactionFactory,
                           IUserSessionStateCache userSessionStateCache,
                           IMfaService mfaService)
                           : base(httpContextAccessor, mapper, configuration)
        {
            _userRepository = userRepository;
            _refreshTokenRepository = refreshTokenRepository;
            _jwtService = jwtService;
            _minioService = minioService;
            _fileRepository = fileRepository;
            _loginAttemptService = loginAttemptService;
            _emailOutboxService = emailOutboxService;
            _criticalEventReporter = criticalEventReporter;
            _transactionFactory = transactionFactory;
            _userSessionStateCache = userSessionStateCache;
            _mfaService = mfaService;
        }

        public async Task<AuthResponseDto> LoginAsync(LoginRequestDto request)
        {
            if (request is null)
                throw new BusinessRuleException(ErrorCode.RequestCannotBeNull);

            var normalizedEmail = request.Email.Trim().ToLowerInvariant();
                var userId = await _userRepository.GetUserIdByEmailAsync(normalizedEmail);
            if (!userId.HasValue)
            {
                await _loginAttemptService.EnsureNotLockedOutAsync(normalizedEmail);
                await _loginAttemptService.RecordFailureAsync(null, normalizedEmail, "InvalidCredentials");
                throw new UnauthorizedException(ErrorCode.InvalidCredentials);
            }

            await using var transaction = await _transactionFactory.BeginTransactionAsync();
            await _refreshTokenRepository.AcquireUserLockAsync(userId.Value);
            await _loginAttemptService.EnsureNotLockedOutAsync(normalizedEmail);
            var user = await _userRepository.GetByEmailTrackedAsync(normalizedEmail);

            if (user is null)
            {
                await _loginAttemptService.RecordFailureAsync(null, normalizedEmail, "InvalidCredentials");
                await transaction.CommitAsync();
                throw new UnauthorizedException(ErrorCode.InvalidCredentials);
            }

            if (user.PasswordSetAt is null || string.IsNullOrWhiteSpace(user.Password))
            {
                await _loginAttemptService.RecordFailureAsync(user, normalizedEmail, "PasswordNotSet");
                await transaction.CommitAsync();
                throw new ForbiddenException("Password has not been set yet.");
            }

            var isPasswordValid = BCrypt.Net.BCrypt.Verify(request.Password, user.Password);

            if (!isPasswordValid)
            {
                await _loginAttemptService.RecordFailureAsync(user, normalizedEmail, "InvalidCredentials");
                await transaction.CommitAsync();
                throw new UnauthorizedException(ErrorCode.InvalidCredentials);
            }

            if (!user.IsActive)
            {
                await _loginAttemptService.RecordFailureAsync(user, normalizedEmail, "InactiveAccount");
                await transaction.CommitAsync();
                throw new ForbiddenException("User account is inactive.");
            }

            if (!UserProfileAccessPolicy.HasRequiredStaffProfile(user))
            {
                await _loginAttemptService.RecordFailureAsync(user, normalizedEmail, "InactiveStaffProfile");
                await transaction.CommitAsync();
                throw new UnauthorizedException(ErrorCode.StaffProfileInactive);
            }

            var challenge = await _mfaService.BeginLoginAsync(user);
            if (challenge != null)
            {
                await transaction.CommitAsync();
                return new AuthResponseDto
                {
                    MfaRequired = true, ChallengeToken = challenge.ChallengeToken, ExpiresAt = challenge.ExpiresAt
                };
            }
            await _loginAttemptService.RecordSuccessAsync(user, normalizedEmail);
            var response = await CreateAndStoreTokenResponseAsync(user);
            await transaction.CommitAsync();
            return response;
        }

        public async Task<AuthResponseDto> RegisterAsync(RegisterRequestDto request)
        {
            await UserRegistrationValidation.EnsureUserDoesNotExistAsync(_userRepository, request.Email, request.Phone);
            var file = await GetAttachableFileAsync(request.FileId);

            var user = Mapper.Map<Domain.Entities.User>(request);
            user.File = file;
            user.PasswordSetAt = DateTime.UtcNow;

            await using var transaction = await _transactionFactory.BeginTransactionAsync();

            try
            {
                await _userRepository.Add(user);
                await _userRepository.SaveChangesAsync();

                var createdUser = await _userRepository.GetByIdWithAuthDetailsTrackedAsync(user.Id);
                if (createdUser is null)
                    throw new BusinessRuleException(ErrorCode.UserNotFound);

                var response = await CreateAndStoreTokenResponseAsync(createdUser);
                await transaction.CommitAsync();

                return response;
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        /// <summary>Parol merhelesinin challenge-ini eyni user kilidi altinda bir defe isledir; MFA-dan evvel token vermir.</summary>
        public async Task<AuthResponseDto> VerifyMfaAsync(MfaVerifyRequestDto request)
        {
            if (request == null || request.Code is not { Length: > 0 and <= 64 })
                throw new BusinessRuleException(ErrorCode.MfaInvalidCode);
            var userId = await _mfaService.FindChallengeUserAsync(request.ChallengeToken);
            if (!userId.HasValue) throw new BusinessRuleException(ErrorCode.MfaChallengeInvalid);
            await using var transaction = await _transactionFactory.BeginTransactionAsync();
            await _refreshTokenRepository.AcquireUserLockAsync(userId.Value);
            var user = await _userRepository.GetByIdWithAuthDetailsTrackedAsync(userId.Value);
            if (user == null || !user.IsActive || user.IsDeleted)
                throw new UnauthorizedException(ErrorCode.SessionInvalid);
            UserProfileAccessPolicy.EnsureHasRequiredStaffProfile(user);
            await _loginAttemptService.EnsureNotLockedOutAsync(user.Email);
            var verification = await _mfaService.VerifyLoginAsync(user, request);
            if (!verification.IsValid)
            {
                await _loginAttemptService.RecordFailureAsync(user, user.Email, nameof(ErrorCode.MfaInvalidCode));
                await _userRepository.SaveChangesAsync();
                await transaction.CommitAsync();
                throw new BusinessRuleException(ErrorCode.MfaInvalidCode);
            }
            await _loginAttemptService.RecordSuccessAsync(user, user.Email);
            var response = await CreateAndStoreTokenResponseAsync(user, mfaVerified: true,
                verification.RecoveryAuthorizationExpiresAt);
            await transaction.CommitAsync();
            return response;
        }

        /// <summary>Tokeni istifadəçi kilidi altında təzədən oxuyub rotasiya edir; təkrar istifadənin sessiya ləğvini ayrıca commit edir.</summary>
        public async Task<AuthResponseDto> RefreshAsync(RefreshTokenRequestDto request)
        {
            if (request is null || string.IsNullOrWhiteSpace(request.RefreshToken))
                throw new UnauthorizedException(ErrorCode.RefreshTokenInvalid);

            var refreshTokenHash = AuthenticationTokenHelper.HashToken(request.RefreshToken);
            var userId = await _refreshTokenRepository.GetUserIdByTokenHashAsync(refreshTokenHash);
            if (!userId.HasValue)
                throw new UnauthorizedException(ErrorCode.RefreshTokenInvalid);

            await using var transaction = await _transactionFactory.BeginTransactionAsync();
            await _refreshTokenRepository.AcquireUserLockAsync(userId.Value);
            var storedToken = await _refreshTokenRepository.GetByTokenHashTrackedAsync(refreshTokenHash);

            if (storedToken is null)
                throw new UnauthorizedException(ErrorCode.RefreshTokenInvalid);

            if (storedToken.RevokedAt is not null)
            {
                if (!string.IsNullOrWhiteSpace(storedToken.ReplacedByTokenHash))
                {
                    await HandleRefreshTokenReuseAsync(storedToken);
                    await transaction.CommitAsync();
                    await InvalidateRefreshSessionAsync(storedToken);
                    throw new ForbiddenException(ErrorCode.RefreshTokenReuseDetected);
                }

                throw new UnauthorizedException(ErrorCode.RefreshTokenInvalid);
            }

            if (storedToken.ExpiresAt <= DateTime.UtcNow)
                throw new UnauthorizedException(ErrorCode.RefreshTokenInvalid);

            if (!storedToken.User.IsActive)
                throw new ForbiddenException("User account is inactive.");

            UserProfileAccessPolicy.EnsureHasRequiredStaffProfile(storedToken.User);
            if (!storedToken.MfaVerified && await _mfaService.RequiresMfaAsync(storedToken.User))
                throw new UnauthorizedException(ErrorCode.SessionInvalid);
            var response = await RotateRefreshTokenAsync(storedToken);
            await transaction.CommitAsync();
            return response;
        }

        /// <summary>Body tokeni rotasiya olunmuş olsa belə həmin sessiyanın aktiv tokenlərini kilid altında bağlayır; digər cihazlara toxunmur.</summary>
        public async Task LogoutSessionAsync(LogoutRequestDto request)
        {
            if (request is null || string.IsNullOrWhiteSpace(request.RefreshToken))
                return;

            var hash = AuthenticationTokenHelper.HashToken(request.RefreshToken);
            var userId = await _refreshTokenRepository.GetUserIdByTokenHashAsync(hash);
            if (!userId.HasValue)
                return;

            await using var transaction = await _transactionFactory.BeginTransactionAsync();
            await _refreshTokenRepository.AcquireUserLockAsync(userId.Value);
            var token = await _refreshTokenRepository.GetByTokenHashTrackedAsync(hash);
            if (token is null)
                return;

            var sessionId = token.SessionId;
            if (string.IsNullOrWhiteSpace(sessionId) && !string.IsNullOrWhiteSpace(token.ReplacedByTokenHash))
            {
                var replacement = await _refreshTokenRepository.GetByTokenHashTrackedAsync(token.ReplacedByTokenHash);
                if (replacement?.UserId == token.UserId)
                    sessionId = replacement.SessionId;
            }

            RevokeRefreshToken(token);
            if (!string.IsNullOrWhiteSpace(sessionId))
                await RevokeActiveRefreshTokensForSessionAsync(token.UserId, sessionId);

            await _refreshTokenRepository.SaveChangesAsync();
            await transaction.CommitAsync();
            if (!string.IsNullOrWhiteSpace(sessionId))
                await _userSessionStateCache.InvalidateSessionAsync(token.UserId, sessionId);
        }

        public async Task LogoutAsync(LogoutRequestDto request)
        {
            await LogoutSessionAsync(request);
        }

        public async Task LogoutAllAsync()
        {
            var currentUserId = GetCurrentUserId();
            await using var transaction = await _transactionFactory.BeginTransactionAsync();
            await _refreshTokenRepository.AcquireUserLockAsync(currentUserId);
            var currentUser = await _userRepository.GetByIdAsync(currentUserId);
            if (currentUser is null)
                throw new UnauthorizedException(ErrorCode.SessionInvalid);

            currentUser.SessionVersion++;
            var activeTokens = await _refreshTokenRepository.GetActiveByUserIdTrackedAsync(currentUserId, DateTime.UtcNow);

            foreach (var token in activeTokens)
            {
                RevokeRefreshToken(token);
            }

            await _userRepository.SaveChangesAsync();
            await transaction.CommitAsync();
            await _userSessionStateCache.InvalidateAsync(currentUserId);
        }

        #region Helpers
        /// <summary>Qeydiyyata yalnız identifikasiyalı yükləyicinin uyğun sərbəst şəklini bağlayır.</summary>
        private async Task<Domain.Entities.File?> GetAttachableFileAsync(int? fileId)
        {
            if (!fileId.HasValue)
                return null;

            var file = await _fileRepository.GetAttachableByIdAsync(fileId.Value);
            if (file is null)
                throw new BusinessRuleException(ErrorCode.FileNotFoundOrAlreadyAttached);

            EnsureCurrentUserCanAttachImage(file);
            file.FileTypeId = (int)FileTypeCode.UserProfileImage;

            return file;
        }

        /// <summary>Tamamlanmis giris ucun sessiya yaradir; berpa icazesini yalniz serverin MFA neticesinden alir.</summary>
        private async Task<AuthResponseDto> CreateAndStoreTokenResponseAsync(Domain.Entities.User user, bool mfaVerified = false,
            DateTime? recoveryAuthorizationExpiresAt = null)
        {
            string? fileUrl = null;

            if (user.File != null)
                fileUrl = await _minioService.GenerateFileUrl(user.File.Token);

            var sessionId = CreateSessionId();
            var refreshToken = await AddRefreshTokenAsync(user, sessionId, mfaVerified, recoveryAuthorizationExpiresAt);

            await _refreshTokenRepository.SaveChangesAsync();

            return Mapper.Map<AuthResponseDto>(new AuthTokenMapData
            {
                AccessToken = _jwtService.GenerateToken(user, fileUrl, sessionId),
                RefreshToken = refreshToken
            });
        }

        /// <summary>Cari sessiya ve MFA tesdiqini rotasiya edir; berpa icazesinin ilkin muddetini ve islenme veziyyetini uzatmadan saxlayir.</summary>
        private async Task<AuthResponseDto> RotateRefreshTokenAsync(Domain.Entities.UserRefreshToken storedToken)
        {
            string? fileUrl = null;

            if (storedToken.User.File != null)
                fileUrl = await _minioService.GenerateFileUrl(storedToken.User.File.Token);

            var refreshToken = _jwtService.GenerateRefreshToken();
            var refreshTokenHash = AuthenticationTokenHelper.HashToken(refreshToken);
            var sessionId = string.IsNullOrWhiteSpace(storedToken.SessionId)
                ? CreateSessionId()
                : storedToken.SessionId;

            storedToken.RevokedAt = DateTime.UtcNow;
            storedToken.RevokedByIp = GetRequestIp();
            storedToken.ReplacedByTokenHash = refreshTokenHash;

            await AddRefreshTokenAsync(storedToken.User, refreshTokenHash, sessionId, storedToken.MfaVerified,
                storedToken.MfaRecoveryAuthorizationExpiresAt, storedToken.MfaRecoveryAuthorizationUsedAt);
            await _refreshTokenRepository.SaveChangesAsync();

            return Mapper.Map<AuthResponseDto>(new AuthTokenMapData
            {
                AccessToken = _jwtService.GenerateToken(storedToken.User, fileUrl, sessionId),
                RefreshToken = refreshToken
            });
        }

        /// <summary>Yeni token hash-ini, MFA tesdiqini ve varsa qisaomurlu berpa icazesini yalniz cari cihaza baglayir.</summary>
        private async Task<string> AddRefreshTokenAsync(Domain.Entities.User user, string sessionId, bool mfaVerified,
            DateTime? recoveryAuthorizationExpiresAt)
        {
            var refreshToken = _jwtService.GenerateRefreshToken();
            await AddRefreshTokenAsync(user, AuthenticationTokenHelper.HashToken(refreshToken), sessionId, mfaVerified,
                recoveryAuthorizationExpiresAt);
            return refreshToken;
        }

        /// <summary>Hazir hash ve MFA/berpa veziyyetini eyni sessiya ailesine yazir; IP, muddet ve Brave metadatasini saxlayir.</summary>
        private async Task AddRefreshTokenAsync(
            Domain.Entities.User user,
            string refreshTokenHash,
            string sessionId,
            bool mfaVerified,
            DateTime? recoveryAuthorizationExpiresAt = null,
            DateTime? recoveryAuthorizationUsedAt = null)
        {
            var refreshToken = Mapper.Map<Domain.Entities.UserRefreshToken>(new RefreshTokenMapData
            {
                UserId = user.Id,
                TokenHash = refreshTokenHash,
                SessionId = sessionId,
                ExpiresAt = DateTime.UtcNow.AddDays(7),
                CreatedByIp = GetRequestIp(),
                UserAgent = SessionDeviceMetadata.Capture(HttpContextAccessor.HttpContext?.Request)
            });

            refreshToken.MfaVerified = mfaVerified;
            refreshToken.MfaRecoveryAuthorizationExpiresAt = recoveryAuthorizationExpiresAt;
            refreshToken.MfaRecoveryAuthorizationUsedAt = recoveryAuthorizationUsedAt;
            await _refreshTokenRepository.Add(refreshToken);
        }

        /// <summary>Təkrar istifadədə yalnız həmin sessiyanı ləğv edir; köhnə sessiyasız token üçün mövcud bütün-sessiyalar qaydasını saxlayır.</summary>
        private async Task HandleRefreshTokenReuseAsync(Domain.Entities.UserRefreshToken reusedToken)
        {
            await _criticalEventReporter.CaptureAsync(new CriticalEvent(
                Category: "auth",
                Name: "refresh_token_reuse",
                Severity: CriticalEventSeverity.Critical,
                Properties: new Dictionary<string, string?>
                {
                    ["errorCode"] = ErrorCode.RefreshTokenReuseDetected.ToString(),
                    ["hasReplacementToken"] = (!string.IsNullOrWhiteSpace(reusedToken.ReplacedByTokenHash)).ToString(),
                    ["wasRevoked"] = (reusedToken.RevokedAt is not null).ToString()
                }));

            if (string.IsNullOrWhiteSpace(reusedToken.SessionId))
            {
                reusedToken.User.SessionVersion++;
                await RevokeAllActiveRefreshTokensAsync(reusedToken.UserId);
            }
            else
            {
                await RevokeActiveRefreshTokensForSessionAsync(reusedToken.UserId, reusedToken.SessionId);
            }

            await _refreshTokenRepository.SaveChangesAsync();
            await EnqueueRefreshTokenReuseEmailAsync(reusedToken.User);
        }

        /// <summary>Yalnız commitdən sonra ləğv olunmuş sessiyanın keşini silir ki, köhnə aktiv vəziyyət yenidən keşə düşməsin.</summary>
        private Task InvalidateRefreshSessionAsync(Domain.Entities.UserRefreshToken token)
            => string.IsNullOrWhiteSpace(token.SessionId)
                ? _userSessionStateCache.InvalidateAsync(token.UserId)
                : _userSessionStateCache.InvalidateSessionAsync(token.UserId, token.SessionId);

        private async Task RevokeAllActiveRefreshTokensAsync(int userId)
        {
            var activeTokens = await _refreshTokenRepository.GetActiveByUserIdTrackedAsync(userId, DateTime.UtcNow);
            foreach (var token in activeTokens)
            {
                RevokeRefreshToken(token);
            }
        }

        private async Task RevokeActiveRefreshTokensForSessionAsync(int userId, string sessionId)
        {
            var activeTokens = await _refreshTokenRepository.GetActiveByUserSessionTrackedAsync(userId, sessionId, DateTime.UtcNow);
            foreach (var token in activeTokens)
            {
                RevokeRefreshToken(token);
            }
        }

        private void RevokeRefreshToken(Domain.Entities.UserRefreshToken refreshToken)
        {
            refreshToken.RevokedAt ??= DateTime.UtcNow;
            refreshToken.RevokedByIp ??= GetRequestIp();
        }

        /// <summary>Refresh token təkrar istifadəsi xəbərdarlığını əvvəlki email outbox və audit əlaqəsi ilə növbəyə yazır.</summary>
        private Task EnqueueRefreshTokenReuseEmailAsync(Domain.Entities.User user)
        {
            var ipAddress = GetRequestIp() ?? "unknown";
            var userAgent = HttpContextAccessor.HttpContext?.Request.Headers[HeaderNames.UserAgent].ToString();
            var body = $"""
            Salam {user.Name},

            Hesabinizda refresh token tekrar istifadəsi askarlandi. Tehlukesizlik ucun butun aktiv sessiyalar baglandi.

            IP address: {ipAddress}
            Cihaz/browser: {userAgent}

            Bu emeliyyati siz etmemisinizse, sifrenizi yenileyin.
            """;

            return _emailOutboxService.EnqueueEmailAsync(
                user.Email,
                $"{user.Name} {user.Surname}",
                "ECafe hesabinizda sessiya tehlukesizliyi xeberdarligi",
                body,
                "RefreshToken",
                user.Id,
                AuditEntityTypes.User,
                user.Id);
        }

        private string? GetRequestIp()
            => HttpContextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString();

        private static string CreateSessionId()
            => Guid.NewGuid().ToString("N");
        #endregion


    }
}
