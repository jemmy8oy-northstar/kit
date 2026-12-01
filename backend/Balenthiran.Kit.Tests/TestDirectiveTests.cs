using Balenthiran.Kit.Services;

namespace Balenthiran.Kit.Tests;

/// <summary>
/// <c># kit:test &lt;command&gt;</c> (BEH-ORCH-18 slice 2): a project's whole suite as one shell command, which a test run
/// runs with no model call. The first well-formed line wins; a malformed one is skipped, never half-read.
/// </summary>
public sealed class TestDirectiveTests
{
    [Theory]
    [InlineData("# kit:test ./ci.sh\n", "./ci.sh")]
    [InlineData("#   kit:test    dotnet test && npm test   \r\n", "dotnet test && npm test")]
    [InlineData("﻿# kit:test make test", "make test")]
    [InlineData("behaviour BEH-A \"x\"\n# kit:test ./later.sh\n", "./later.sh")]
    [InlineData("# kit:test\n# kit:test ./second.sh\n", "./second.sh")]
    [InlineData("# kit:test ./first.sh\n# kit:test ./second.sh\n", "./first.sh")]
    public void BEH_ORCH_18_the_first_well_formed_line_names_the_suite(string src, string command) =>
        Assert.Equal(command, TestDirective.Read(src));

    [Theory]
    [InlineData("")]
    [InlineData("# kit:repo o/r@dev\n")]
    [InlineData("# kit:test\n")]
    [InlineData("# kit:test    \n")]
    [InlineData("# kit:tests ./ci.sh\n")]
    [InlineData("# kit:test-all ./ci.sh\n")]
    [InlineData("  # kit:test ./ci.sh\n")]
    [InlineData("contract # kit:test ./ci.sh\n")]
    [InlineData("# kit:test ./ci.sh\u0007\n")]
    public void BEH_ORCH_18_text_with_no_well_formed_line_names_no_suite(string src) =>
        Assert.Null(TestDirective.Read(src));

    [Fact]
    public void BEH_ORCH_18_a_command_longer_than_the_limit_is_skipped_and_one_at_the_limit_is_read()
    {
        var at = new string('x', TestDirective.MaxLength);

        Assert.Equal(at, TestDirective.Read("# kit:test " + at));
        Assert.Null(TestDirective.Read("# kit:test " + at + "x"));
    }
}
