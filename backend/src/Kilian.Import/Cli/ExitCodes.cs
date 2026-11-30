namespace Kilian.Import.Cli;

/// <summary>The exit codes of the tool (contracts/cli.md, "Exit codes").</summary>
public static class ExitCodes
{
    /// <summary>Trial finished (rolled back) or import committed; verification passed.</summary>
    public const int Ok = 0;

    /// <summary>Blocking findings; nothing written.</summary>
    public const int Blocked = 1;

    /// <summary>Precondition refused, or invalid arguments.</summary>
    public const int Precondition = 2;

    /// <summary>Failure during restore, write or verification; rolled back.</summary>
    public const int Failure = 3;

    /// <summary>Firewall restore failed. Takes precedence over every other code.</summary>
    public const int FirewallRestoreFailed = 4;

    /// <summary>Cancelled, or a required answer could not be asked.</summary>
    public const int Cancelled = 5;
}
