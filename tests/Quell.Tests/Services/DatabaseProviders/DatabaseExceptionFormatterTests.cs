using System.Reflection;
using Quell.Services.DatabaseProviders;

namespace Quell.Tests.Services.DatabaseProviders;

public class DatabaseExceptionFormatterTests
{
    [Fact]
    public void Format_NullException_ReturnsUnknownError()
    {
        Assert.Equal("Unknown database error.", DatabaseExceptionFormatter.Format(null!));
    }

    [Fact]
    public void Format_SingleException_ReturnsTrimmedMessage()
    {
        var ex = new InvalidOperationException("  Connection refused  ");
        Assert.Equal("Connection refused", DatabaseExceptionFormatter.Format(ex));
    }

    [Fact]
    public void Format_NestedExceptions_JoinsWithArrow()
    {
        var ex = new InvalidOperationException("Outer failure", new TimeoutException("Timed out"));
        Assert.Equal("Outer failure -> Timed out", DatabaseExceptionFormatter.Format(ex));
    }

    [Fact]
    public void Format_UnwrapsAggregateAndTargetInvocationExceptions()
    {
        var inner = new IOException("Socket reset");
        var agg = new AggregateException("One or more errors occurred.", new TargetInvocationException("wrapper", inner));

        var formatted = DatabaseExceptionFormatter.Format(agg);

        Assert.Equal("Socket reset", formatted);
    }

    [Fact]
    public void Format_DeduplicatesAdjacentContainedMessages()
    {
        var inner = new Exception("Access denied");
        var outer = new Exception("Login failed: Access denied for user", inner);

        var formatted = DatabaseExceptionFormatter.Format(outer);

        Assert.Equal("Login failed: Access denied for user", formatted);
    }

    [Fact]
    public void Format_LimitsChainDepthToSix()
    {
        Exception current = new Exception("L7");
        for (var i = 6; i >= 1; i--)
            current = new Exception($"L{i}", current);

        var formatted = DatabaseExceptionFormatter.Format(current);

        Assert.Equal("L1 -> L2 -> L3 -> L4 -> L5 -> L6", formatted);
    }

    [Fact]
    public void Format_WhitespaceMessage_FallsBackToExceptionTypeName()
    {
        var ex = new InvalidOperationException("   ");
        Assert.Equal(nameof(InvalidOperationException), DatabaseExceptionFormatter.Format(ex));
    }
}
