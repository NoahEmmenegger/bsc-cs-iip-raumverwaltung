using FluentValidation;
using RoomManagement.Application.Common;
using RoomManagement.Application.Users;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Common;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Authentication;

internal static class SessionRepositoryExtensions
{
    /// <summary>Starts a session for the user and queues it for saving.</summary>
    public static StartedSession StartFor(this ISessionRepository sessions, User user, DateTimeOffset now)
    {
        var session = Session.Start(user.Id, now, out var token);
        sessions.Add(session);

        return new StartedSession(new SessionDto(UserDto.From(user), session.ExpiresAt), token);
    }
}

/// <summary>
/// Creates an account for someone who signs up in the web interface, and logs them in. The account is always a
/// <see cref="UserRole.Member"/>; the role is not something a request can ask for.
/// </summary>
public sealed class RegisterUserHandler(
    IUserRepository users,
    IUserCredentialRepository credentials,
    ISessionRepository sessions,
    IPasswordHasher hasher,
    IUnitOfWork unitOfWork,
    IClock clock,
    IValidator<RegisterRequest> validator)
{
    public async Task<Result<StartedSession>> HandleAsync(RegisterRequest request, CancellationToken cancellationToken)
    {
        if (await validator.ValidateToErrorAsync(request, cancellationToken) is { } validationError)
            return validationError;

        // An email that exists is taken, also when its user has no password: nobody gets to claim the account of
        // someone else (an admin, say) by signing up with their address.
        var email = User.NormalizeEmail(request.Email);
        if (await users.EmailExistsAsync(email, cancellationToken))
            return UserErrors.EmailTaken(email);

        var now = clock.UtcNow;
        var user = User.Create(email, request.DisplayName, UserRole.Member, now);
        users.Add(user);
        credentials.Add(UserCredential.Create(user.Id, hasher.Hash(request.Password), now));

        await sessions.DeleteExpiredAsync(now, cancellationToken);
        var started = sessions.StartFor(user, now);

        // Someone who signs up with the same email at the same moment hits the unique index and gets the same answer
        // (user_email_taken) from there; nothing of this request is stored then.
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return started;
    }
}

/// <summary>
/// Checks an email and a password and starts a session. Whatever is wrong with the credentials, the answer is the
/// same, and a wrong password is counted against the account, which is locked after too many of them.
/// </summary>
public sealed class LoginHandler(
    IUserRepository users,
    IUserCredentialRepository credentials,
    ISessionRepository sessions,
    IPasswordHasher hasher,
    IUnitOfWork unitOfWork,
    IClock clock,
    IValidator<LoginRequest> validator)
{
    /// <returns>
    /// A validation error if something was left out; otherwise the new session, <c>invalid_credentials</c> (401) for
    /// every wrong combination, or <c>login_locked</c> (429) while the account is locked.
    /// </returns>
    public async Task<Result<StartedSession>> HandleAsync(LoginRequest request, CancellationToken cancellationToken)
    {
        if (await validator.ValidateToErrorAsync(request, cancellationToken) is { } validationError)
            return validationError;

        var now = clock.UtcNow;
        var user = await FindUserAsync(request.Email, cancellationToken);
        var credential = user is null ? null : await credentials.GetByUserIdAsync(user.Id, cancellationToken);

        if (user is not { IsActive: true } || credential is null)
        {
            // Nothing to compare with. Spend the time a real check takes, so that the answer does not come faster for
            // an address that nobody has.
            hasher.Verify(request.Password, null);
            return AuthErrors.InvalidCredentials();
        }

        if (credential.IsLocked(now))
            return AuthErrors.LoginLocked(credential.LockedUntil!.Value);

        var check = credential.RecordAttempt(hasher.Verify(request.Password, credential.PasswordHash), now);

        StartedSession? started = null;
        if (check == CredentialCheckResult.Verified)
        {
            await sessions.DeleteExpiredAsync(now, cancellationToken);
            started = sessions.StartFor(user, now);
        }

        try
        {
            // Stores the wrong attempt (and the lock), or the reset and the session after a right password.
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DataConflictException)
        {
            // Another request changed the same credential at the same moment. Whichever request the database accepted
            // first is the one that counts; this one is refused (and has no session), so that guesses made in parallel
            // cannot get past the limit.
            return AuthErrors.InvalidCredentials();
        }

        return check switch
        {
            CredentialCheckResult.Verified => started!,
            CredentialCheckResult.Locked => AuthErrors.LoginLocked(credential.LockedUntil!.Value),
            _ => AuthErrors.InvalidCredentials(),
        };
    }

    private async Task<User?> FindUserAsync(string email, CancellationToken cancellationToken)
    {
        string normalized;
        try
        {
            normalized = User.NormalizeEmail(email);
        }
        catch (DomainException)
        {
            return null; // not an address at all, so nobody has it
        }

        return await users.GetByEmailAsync(normalized, cancellationToken);
    }
}

/// <summary>Ends a session. Logging out twice, or without a session, is not an error.</summary>
public sealed class LogoutHandler(ISessionRepository sessions, IUnitOfWork unitOfWork)
{
    public async Task<Result> HandleAsync(string? token, CancellationToken cancellationToken)
    {
        if (!Session.IsWellFormedToken(token))
            return Result.Success();

        var session = await sessions.GetByTokenHashAsync(Session.HashToken(token), cancellationToken);
        if (session is null)
            return Result.Success();

        sessions.Remove(session);

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DataConflictException)
        {
            // The session was removed by another request at the same moment, which is what was asked for.
        }

        return Result.Success();
    }
}

/// <summary>Answers "who is logged in?" for the session that <see cref="SessionAuthenticator"/> found for the request.</summary>
public sealed class GetCurrentSessionHandler
{
    /// <param name="session">The session of the request, or null if it has no valid login.</param>
    public Result<SessionDto> Handle(SessionDto? session) =>
        session is null ? AuthErrors.LoginRequired() : session;
}

/// <summary>Finds out who a session token belongs to. This is asked on every request that carries a session cookie.</summary>
public sealed class SessionAuthenticator(ISessionRepository sessions, IClock clock)
{
    /// <returns>The user and the end of the session, or null for a token that is unknown, expired or of an inactive user.</returns>
    public async Task<SessionDto?> AuthenticateAsync(string? token, CancellationToken cancellationToken)
    {
        if (!Session.IsWellFormedToken(token))
            return null;

        var now = clock.UtcNow;
        var active = await sessions.FindActiveAsync(Session.HashToken(token), now, cancellationToken);

        // The query filters these as well; a session must never get through on the strength of a query alone.
        if (active is null || active.Session.IsExpired(now) || !active.User.IsActive)
            return null;

        return new SessionDto(UserDto.From(active.User), active.Session.ExpiresAt);
    }
}
