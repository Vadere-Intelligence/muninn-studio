using Muninn.Core.Pipeline;
using Xunit;

namespace Muninn.Core.Tests;

/// <summary>Paths with colons and apostrophes survive an ffmpeg filter argument (BE-B03).</summary>
public class FilterEscapingTests
{
    [Fact]
    public void AudioFx_EscapePath_keeps_the_old_form_without_apostrophes_and_quotes_with_them()
    {
        Assert.Equal("/m/a\\:b.rnnn", AudioFx.EscapePath("/m/a:b.rnnn"));
        Assert.Equal("'/m/it\\'\\''s.rnnn'", AudioFx.EscapePath("/m/it's.rnnn"));
    }
}
