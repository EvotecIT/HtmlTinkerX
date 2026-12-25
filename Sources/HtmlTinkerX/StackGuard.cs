using System;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace HtmlTinkerX;

/// <summary>Runs work that calls itself deeply on a thread with enough stack, because a stack overflow ends the process.</summary>
internal static class StackGuard {
    internal const int BaseStack = 1024 * 1024;

    /// <summary>Runs on the calling thread when no extra stack is needed.</summary>
    internal static T Run<T>(Func<T> action, int stackSize) {
        if (stackSize <= 0) return action();
        T result = default!;
        ExceptionDispatchInfo? error = null;
        Thread thread = new(() => {
            try {
                result = action();
            } catch (Exception exception) {
                error = ExceptionDispatchInfo.Capture(exception);
            }
        }, stackSize) { IsBackground = true };
        thread.Start();
        thread.Join();
        error?.Throw();
        return result;
    }
}
