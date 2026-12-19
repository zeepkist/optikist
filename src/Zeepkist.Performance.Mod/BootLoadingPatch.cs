using UnityEngine;

namespace ZeepCentraal.Optikist;

internal static class BootLoadingPatch
{
    private static AsyncOperation? _operation;
    private static ThreadPriority _previous;

    public static void Postfix(AsyncOperation ___asyncLoad)
    {
        if (!PerformanceRuntime.Active || ___asyncLoad == null || ___asyncLoad.isDone || _operation != null)
            return;

        _operation = ___asyncLoad;
        _previous = Application.backgroundLoadingPriority;
        Application.backgroundLoadingPriority = ThreadPriority.High;
        _operation.completed += Completed;
    }

    private static void Completed(AsyncOperation operation)
    {
        if (ReferenceEquals(operation, _operation)) Restore();
    }

    public static void Restore()
    {
        if (_operation == null) return;
        _operation.completed -= Completed;
        _operation = null;
        if (Application.backgroundLoadingPriority == ThreadPriority.High)
            Application.backgroundLoadingPriority = _previous;
    }
}
