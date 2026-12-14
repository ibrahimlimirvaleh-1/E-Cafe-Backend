using Xunit;

namespace ECafe.Tests;

public sealed class PreselectionBrowserFactAttribute : FactAttribute
{
    /// <summary>Brauzer E2E-ni yalniz explicit lokal runner ve isolated PG verildikde basladir.</summary>
    public PreselectionBrowserFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ECAFE_STOCK_TEST_CONNECTION")) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ECAFE_D_BROWSER_SCRIPT")))
            Skip = "Provide an isolated PostgreSQL cluster and explicit ECAFE_D_BROWSER_SCRIPT.";
    }
}

