using Balenthiran.Kit.Services;

namespace Balenthiran.Kit.Tests;

/// <summary>
/// kit-ui.beh <c>BEH-SECAGENT-1</c>: the security agent is a per-project switch in Settings, off until he turns it on.
/// The switch is the <c># kit:security</c> line in the project's primary file, as the scheduled review's cadence is.
/// </summary>
public class SecurityAgentTests
{
    private const string Plain = "# kit:repo o/r@dev\n\nbehaviour BEH-A \"A user sees the list\"\n  actor engineer\n";

    [Fact]
    public void BEH_SECAGENT_1_the_security_agent_is_off_unless_the_primary_file_says_on()
    {
        Assert.False(SecurityDirective.Read(Plain));
        Assert.False(SecurityDirective.Read("# kit:security maybe\n" + Plain));
        Assert.False(SecurityDirective.Read("# kit:security-audit on\n" + Plain));
        Assert.True(SecurityDirective.Read(SecurityDirective.Line(true) + "\n" + Plain));
    }

    [Fact]
    public void BEH_SECAGENT_1_switching_it_on_writes_the_line_and_switching_it_off_removes_it()
    {
        var writer = new CorpusWriter(new CorpusParser());

        var on = writer.SetSecurity(Plain, true);
        Assert.True(on.Ok);
        Assert.True(SecurityDirective.Read(on.Text!));
        Assert.Equal(on.Text, writer.SetSecurity(on.Text!, true).Text);

        var off = writer.SetSecurity(on.Text!, false);
        Assert.True(off.Ok);
        Assert.False(SecurityDirective.Read(off.Text!));
        Assert.Equal(Plain, off.Text);
    }
}
