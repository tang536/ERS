using ERental.Services;

namespace ERental.Tests;

public class ErrorTextTests
{
    private sealed class MySqlException(string message) : Exception(message);

    [Theory]
    [InlineData("Unable to connect to any of the specified MySQL hosts.")]
    [InlineData("Connect Timeout expired.")]
    [InlineData("Reading from the stream has failed.")]
    [InlineData("Too many connections")]
    [InlineData("Access denied for user 'erental'@'localhost'")]
    public void ConnectionFailuresAreInfrastructureAndNotHandled(string message)
    {
        var ex = new InvalidOperationException("wrapper", new MySqlException(message));

        Assert.True(ErrorText.IsInfrastructure(ex));
        Assert.False(ErrorText.IsHandled(ex));
        Assert.Equal(ErrorText.Unavailable, ErrorText.Safe(ex));
    }

    [Fact]
    public void TimeoutAndSocketErrorsAreInfrastructure()
    {
        Assert.True(ErrorText.IsInfrastructure(new TimeoutException()));
        Assert.True(ErrorText.IsInfrastructure(new System.Net.Sockets.SocketException()));
    }

    [Fact]
    public void DataErrorsStayClientErrors()
    {
        var ex = new InvalidOperationException("wrapper", new MySqlException("Duplicate entry 'A001' for key 'uk_order_no'"));

        Assert.False(ErrorText.IsInfrastructure(ex));
        Assert.True(ErrorText.IsHandled(ex));
        Assert.Contains("已存在", ErrorText.Safe(ex), StringComparison.Ordinal);
    }

    [Fact]
    public void LockWaitTimeoutIsNotInfrastructure()
    {
        var ex = new MySqlException("Lock wait timeout exceeded; try restarting transaction");

        Assert.False(ErrorText.IsInfrastructure(ex));
        Assert.True(ErrorText.IsHandled(ex));
    }

    [Fact]
    public void UnexpectedErrorFallsBackToGeneric()
    {
        var ex = new InvalidOperationException("some internal detail");

        Assert.False(ErrorText.IsHandled(ex));
        Assert.Equal(ErrorText.Generic, ErrorText.Safe(ex));
    }
}
