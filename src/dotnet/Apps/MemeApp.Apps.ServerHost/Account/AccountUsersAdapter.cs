using ActualLab.CommandR;
using ActualLab.Fusion;
using ActualLab.Fusion.Authentication;
using MemeApp.Apps.UI.Core.Account;
using MemeApp.Users.Contracts;
using MemeApp.Users.Core;

namespace MemeApp.Apps.ServerHost.Account;

internal sealed class AccountUsersAdapter(
    ICommander commander,
    ISessionResolver sessionResolver,
    IAuth auth)
{
    private Session? _session;
    private ConfirmationPurpose _purpose;
    private bool _blocked;
    private Guid? _restoredChallengeId;

    public Guid? RestoredChallengeId => _restoredChallengeId;

    public bool? PendingIsSignUp => _purpose switch
    {
        ConfirmationPurpose.SignUp => true,
        ConfirmationPurpose.SignIn => false,
        _ => null,
    };

    public void RestorePending(Session session, LocalPendingConfirmation pending)
    {
        _session = session;
        _purpose = pending.IsSignUp ? ConfirmationPurpose.SignUp : ConfirmationPurpose.SignIn;
        _restoredChallengeId = pending.ChallengeId;
    }

    public async Task<AccountInteractionOutcome> RegisterAsync((string Login, string Email, string Password) values)
    {
        if (!Login.Validate(values.Login) || !Email.Validate(values.Email) || !Password.Validate(values.Password))
        {
            return AccountInteractionOutcome.Rejected;
        }

        var (session, alreadySignedIn) = await BeginAsync().ConfigureAwait(false);
        if (alreadySignedIn)
        {
            return AccountInteractionOutcome.AlreadySignedIn;
        }

        if (session is null)
        {
            return AccountInteractionOutcome.Unknown;
        }

        var result = await commander
            .Call(new SignUpCommand(
                session,
                Login.New(values.Login),
                Email.New(values.Email),
                Password.New(values.Password)))
            .ConfigureAwait(false);

        return result.Status switch
        {
            SignUpStartingStatus.AwaitingConfirmation => AwaitCode(session, ConfirmationPurpose.SignUp),
            SignUpStartingStatus.LoginOrEmailUnavailable => Retry(AccountInteractionOutcome.Rejected),
            SignUpStartingStatus.TryAgainLater => Retry(AccountInteractionOutcome.RetryLater),
            _ => AccountInteractionOutcome.Unknown,
        };
    }

    public async Task<AccountInteractionOutcome> SignInAsync((string Identifier, string Password) values)
    {
        if ((!Login.Validate(values.Identifier) && !Email.Validate(values.Identifier)) ||
            !Password.Validate(values.Password))
        {
            return AccountInteractionOutcome.Rejected;
        }

        var (session, alreadySignedIn) = await BeginAsync().ConfigureAwait(false);
        if (alreadySignedIn)
        {
            return AccountInteractionOutcome.AlreadySignedIn;
        }

        if (session is null)
        {
            return AccountInteractionOutcome.Unknown;
        }

        var result = await commander
            .Call(new SignInCommand(session, values.Identifier, Password.New(values.Password)))
            .ConfigureAwait(false);

        return result.Status switch
        {
            SignInStartingStatus.AwaitingSignInConfirmation => AwaitCode(session, ConfirmationPurpose.SignIn),
            SignInStartingStatus.AwaitingSignUpConfirmation => AwaitCode(session, ConfirmationPurpose.SignUp),
            SignInStartingStatus.InvalidCredentials => Retry(AccountInteractionOutcome.Rejected),
            SignInStartingStatus.TryAgainLater => Retry(AccountInteractionOutcome.RetryLater),
            _ => AccountInteractionOutcome.Unknown,
        };
    }

    public async Task<AccountInteractionOutcome> ConfirmAsync(
        string code,
        LocalPendingConfirmationReader? pendingReader = null)
    {
        if (_blocked || _session is null || _purpose == ConfirmationPurpose.None ||
            !sessionResolver.HasSession || !ConfirmationCode.Validate(code))
        {
            return AccountInteractionOutcome.Unknown;
        }

        var session = await sessionResolver
            .GetSession()
            .ConfigureAwait(false);
        if (!session.Equals(_session))
        {
            _blocked = true;
            return AccountInteractionOutcome.Unknown;
        }

        _blocked = true;
        if (_restoredChallengeId is not null)
        {
            if (pendingReader is null)
            {
                return AccountInteractionOutcome.Unknown;
            }

            var pending = await pendingReader
                .GetAsync(session, _purpose == ConfirmationPurpose.SignUp)
                .ConfigureAwait(false);
            if (pending?.ChallengeId != _restoredChallengeId)
            {
                return AccountInteractionOutcome.Unknown;
            }
        }

        var confirmationCode = ConfirmationCode.New(code);
        try
        {
            if (_purpose == ConfirmationPurpose.SignUp)
            {
                await commander
                    .Call(new ConfirmSignUpCommand(session, confirmationCode))
                    .ConfigureAwait(false);
            }
            else
            {
                await commander
                    .Call(new ConfirmSignInCommand(session, confirmationCode))
                    .ConfigureAwait(false);
            }
        }
        catch (ConfirmationCodeRejectedException)
        {
            _blocked = false;
            return AccountInteractionOutcome.Rejected;
        }
        catch (ConfirmationAttemptsExhaustedException)
        {
            return AccountInteractionOutcome.AttemptsExhausted;
        }

        var info = await auth
            .GetAuthInfo(session)
            .ConfigureAwait(false);
        return info?.IsAuthenticated() == true
            ? AccountInteractionOutcome.Confirmed
            : AccountInteractionOutcome.Unknown;
    }

    private async Task<(Session? Session, bool AlreadySignedIn)> BeginAsync()
    {
        if (_blocked || _purpose != ConfirmationPurpose.None || !sessionResolver.HasSession)
        {
            return (null, false);
        }

        _blocked = true;
        var session = await sessionResolver
            .GetSession()
            .ConfigureAwait(false);
        var info = await auth
            .GetAuthInfo(session)
            .ConfigureAwait(false);
        return info?.IsAuthenticated() == true ? (null, true) : (session, false);
    }

    private AccountInteractionOutcome AwaitCode(Session session, ConfirmationPurpose purpose)
    {
        _session = session;
        _purpose = purpose;
        _blocked = false;
        return AccountInteractionOutcome.AwaitingCode;
    }

    private AccountInteractionOutcome Retry(AccountInteractionOutcome outcome)
    {
        _blocked = false;
        return outcome;
    }

    private enum ConfirmationPurpose
    {
        None,
        SignUp,
        SignIn,
    }
}
