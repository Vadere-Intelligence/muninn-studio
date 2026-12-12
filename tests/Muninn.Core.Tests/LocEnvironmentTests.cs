using System.Globalization;
using Muninn.Core.Localization;

namespace Muninn.Core.Tests;

/// <summary>The language of a command-line run.</summary>
public sealed class LocEnvironmentTests
{
    private static Func<string, string?> Env(params (string Name, string Value)[] values)
    {
        return name => values.FirstOrDefault(v => v.Name == name).Value;
    }

    [Fact]
    public void TheOptionWinsThenMuninnLangThenTheLocaleThenTheSystem()
    {
        var english = CultureInfo.InvariantCulture;
        Assert.Equal("es", Loc.FromEnvironment("es", Env(("MUNINN_LANG", "en")), english));
        Assert.Equal("en", Loc.FromEnvironment(null, Env(("MUNINN_LANG", "en"), ("LANG", "es_ES.UTF-8")), english));
        Assert.Equal("es", Loc.FromEnvironment(null, Env(("LANG", "es_ES.UTF-8")), english));
        Assert.Equal("en", Loc.FromEnvironment(null, Env(("LC_ALL", "en_GB.UTF-8"), ("LANG", "es_ES.UTF-8")), english));
        Assert.Equal("es", Loc.FromEnvironment(null, Env(("LC_ALL", "C"), ("LANG", "es_ES.UTF-8")), english));
        Assert.Equal("en", Loc.FromEnvironment(null, Env(), english));
    }
}
