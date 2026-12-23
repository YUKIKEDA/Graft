using System.Text.Json;
using Graft.Core.Diagnostics;
using Graft.Protocol;

namespace Graft.Core.Tests;

/// <summary>
/// Guards the scope that stores Expect failures and reports them together.
/// </summary>
public sealed class SoftAssertScopeTests
{
    /// <summary>
    /// Two failed checks and one success become one exception with both reports.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A fresh soft-assert scope
    /// - Two tasks that fault with expect.failed reports
    /// - One completed task
    ///
    /// Steps:
    /// - Check the failing task, the completed task, then the second failing task
    /// - Dispose the scope
    /// - Serialize the aggregate report
    ///
    /// Expected:
    /// - Dispose throws expect.failed with step softAssert and two nested failures
    /// - The success is not included
    /// - The first failure is the inner exception
    /// - A report without failures omits the failures property
    /// </remarks>
    [Fact]
    public async Task Dispose_ThrowsAggregate_WithEachFailureReport()
    {
        var soft = new SoftAssertScope();
        await soft.Check(Task.FromException(Fail("expect.name", "Ready", "Busy")));
        await soft.Check(Task.CompletedTask);
        await soft.Check(Task.FromException<int>(Fail("expect.value", "1", "2")));

        var ex = await Assert.ThrowsAsync<GraftException>(async () => await soft.DisposeAsync());

        Assert.Equal(GraftErrorCodes.ExpectFailed, ex.Code);
        Assert.Equal(2, soft.FailureCount);
        Assert.Contains("Ready", ex.Message, StringComparison.Ordinal);
        Assert.Contains("2", ex.Message, StringComparison.Ordinal);
        Assert.Equal("expect.name", ex.InnerException!.Message);
        var report = ex.Report!;
        Assert.Equal(FailureSteps.SoftAssert, report.Step);
        Assert.Equal("0 failures", report.Expected);
        Assert.Equal("2 failures", report.Actual);
        Assert.True(report.TimedOut);
        Assert.Equal(["expect.name", "expect.value"], report.Failures!.Select(item => item.Step).ToArray());
        Assert.Equal("Busy", report.Failures![0].Actual);

        var decoded = FailureReportJson.Deserialize(FailureReportJson.Serialize(report));
        Assert.Equal(2, decoded.Failures!.Count);

        var single = new FailureReport
        {
            Step = FailureSteps.ExpectName,
            TimedOut = false,
            Selector = new FailureReportSelector { AutomationId = "Status" },
        };
        using var doc = JsonDocument.Parse(FailureReportJson.Serialize(single));
        Assert.False(doc.RootElement.TryGetProperty("failures", out _));

        await soft.DisposeAsync();
    }

    /// <summary>
    /// A scope with only successful checks disposes quietly.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A fresh soft-assert scope
    ///
    /// Steps:
    /// - Check a completed task inside await using
    ///
    /// Expected:
    /// - Dispose does not throw and the failure count stays zero
    /// </remarks>
    [Fact]
    public async Task Dispose_DoesNotThrow_WhenEveryCheckPasses()
    {
        var soft = new SoftAssertScope();
        await using (soft)
        {
            await soft.Check(Task.CompletedTask);
            Assert.Equal(0, soft.FailureCount);
        }
    }

    /// <summary>
    /// Exceptions other than GraftException leave the scope and are not stored.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A fresh soft-assert scope
    /// - A task that faults with InvalidOperationException
    ///
    /// Steps:
    /// - Check that task
    /// - Dispose the scope
    /// - Check again after dispose
    ///
    /// Expected:
    /// - Check throws InvalidOperationException and stores nothing
    /// - Dispose does not throw
    /// - A later check throws ObjectDisposedException
    /// </remarks>
    [Fact]
    public async Task Check_PropagatesNonGraftExceptions_AndRejectsUseAfterDispose()
    {
        var soft = new SoftAssertScope();

        await Assert.ThrowsAsync<InvalidOperationException>(() => soft.Check(Task.FromException(new InvalidOperationException("nope"))));

        Assert.Equal(0, soft.FailureCount);
        await soft.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => soft.Check(Task.CompletedTask));
    }

    /// <summary>
    /// A GraftException without a report still appears in the aggregate.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A GraftException that has a code and message but no FailureReport
    ///
    /// Steps:
    /// - Check the faulted task and dispose
    ///
    /// Expected:
    /// - The nested failure uses the exception code as expected and the message as actual
    /// </remarks>
    [Fact]
    public async Task Dispose_FillsFallbackReport_WhenFailureHasNoReport()
    {
        var soft = new SoftAssertScope();
        await soft.Check(Task.FromException(new GraftException(GraftErrorCodes.PipeDisconnected, "pipe closed")));

        var ex = await Assert.ThrowsAsync<GraftException>(async () => await soft.DisposeAsync());

        var nested = Assert.Single(ex.Report!.Failures!);
        Assert.Equal(FailureSteps.SoftAssert, nested.Step);
        Assert.Equal(GraftErrorCodes.PipeDisconnected, nested.Expected);
        Assert.Equal("pipe closed", nested.Actual);
        Assert.False(nested.TimedOut);
    }

    /// <summary>
    /// Concurrent failing checks record every failure without corruption or loss.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A fresh soft-assert scope
    /// - 200 concurrent tasks that each fault with a distinct GraftException after yielding
    ///
    /// Steps:
    /// - Run all Check calls concurrently with Task.WhenAll
    /// - Verify FailureCount and dispose the scope
    ///
    /// Expected:
    /// - All 200 failures are counted in FailureCount
    /// - Dispose throws expect.failed with 200 nested failure reports
    /// </remarks>
    [Fact]
    public async Task Check_ConcurrentFailures_RecordsEveryFailure()
    {
        const int count = 200;
        var soft = new SoftAssertScope();
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tasks = Enumerable
            .Range(0, count)
            .Select(i =>
                soft.Check(
                    Task.Run(async () =>
                    {
                        await start.Task.ConfigureAwait(false);
                        throw Fail($"expect.item.{i}", "ok", $"fail-{i}");
                    })
                )
            )
            .ToArray();

        start.SetResult();
        await Task.WhenAll(tasks);

        Assert.Equal(count, soft.FailureCount);
        var ex = await Assert.ThrowsAsync<GraftException>(async () => await soft.DisposeAsync());
        Assert.Equal(GraftErrorCodes.ExpectFailed, ex.Code);
        Assert.Equal(count, ex.Report!.Failures!.Count);
    }

    /// <summary>
    /// A check that faults after DisposeAsync throws ObjectDisposedException instead of losing the failure.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A fresh soft-assert scope
    /// - A TaskCompletionSource representing an in-flight operation
    ///
    /// Steps:
    /// - Start Check on the pending task
    /// - Call DisposeAsync before the task faults
    /// - Fault the task with a GraftException
    /// - Await the Check task
    ///
    /// Expected:
    /// - Check throws ObjectDisposedException containing the original GraftException as InnerException
    /// - FailureCount remains zero
    /// </remarks>
    [Fact]
    public async Task Check_FaultsAfterDispose_ThrowsObjectDisposedException()
    {
        var soft = new SoftAssertScope();
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var checkTask = soft.Check(tcs.Task);

        await soft.DisposeAsync();
        var original = Fail("expect.late", "Ready", "Busy");
        tcs.SetException(original);

        var ex = await Assert.ThrowsAsync<ObjectDisposedException>(() => checkTask);
        Assert.Same(original, ex.InnerException);
        Assert.Contains("expect.late", ex.Message, StringComparison.Ordinal);
        Assert.Equal(0, soft.FailureCount);
    }

    /// <summary>
    /// A check that completes normally after DisposeAsync throws ObjectDisposedException.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A fresh soft-assert scope
    /// - A TaskCompletionSource representing an in-flight operation
    ///
    /// Steps:
    /// - Start Check on the pending task
    /// - Call DisposeAsync before the task completes
    /// - Complete the task normally
    /// - Await the Check task
    ///
    /// Expected:
    /// - Check throws ObjectDisposedException
    /// </remarks>
    [Fact]
    public async Task Check_CompletesAfterDispose_ThrowsObjectDisposedException()
    {
        var soft = new SoftAssertScope();
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var checkTask = soft.Check(tcs.Task);

        await soft.DisposeAsync();
        tcs.SetResult();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => checkTask);
    }

    private static GraftException Fail(string step, string expected, string actual) =>
        new(
            GraftErrorCodes.ExpectFailed,
            step,
            new FailureReport
            {
                Step = step,
                Expected = expected,
                Actual = actual,
                TimedOut = true,
                Selector = new FailureReportSelector { AutomationId = "Status" },
            }
        );
}
