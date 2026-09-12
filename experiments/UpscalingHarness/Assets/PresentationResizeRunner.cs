using System;
using UnityEngine;

// Fresh full rendering lifecycle at each actual window size. No rendering during
// asynchronous SetResolution settlement; internal resize coverage stays intact.
public sealed class PresentationResizeRunner : MonoBehaviour
{
    private readonly int[] _widths = { 1280, 960, 1280 };
    private int _stage, _stableFrames, _completedFrame = -1;
    private bool _requested, _running, _finished;
    private float _deadline;

    private void Update()
    {
        if (_finished || _running || Time.frameCount <= _completedFrame) return;
        try
        {
            if (Application.isEditor || Application.isBatchMode)
                throw new InvalidOperationException("Resize gate requires a windowed standalone player.");
            if (_stage == _widths.Length)
            {
                _finished = true;
                Debug.Log($"Upscaling harness post-processing-presentation-resize gate PASSED: {SystemInfo.graphicsDeviceType}.");
                Application.Quit(0);
                return;
            }
            int width = _widths[_stage], height = width * 9 / 16;
            if (!_requested)
            {
                Screen.SetResolution(width, height, FullScreenMode.Windowed);
                _requested = true; _stableFrames = 0;
                _deadline = Time.realtimeSinceStartup + 15;
                Debug.Log($"Presentation resize requested: stage={_stage}, size={width}x{height}");
                return;
            }
            if (Time.realtimeSinceStartup > _deadline)
                throw new InvalidOperationException($"Window resize did not settle: expected={width}x{height}, actual={Screen.width}x{Screen.height}, mode={Screen.fullScreenMode}");
            if (Screen.width != width || Screen.height != height || Screen.fullScreenMode != FullScreenMode.Windowed)
            {
                _stableFrames = 0;
                return;
            }
            if (++_stableFrames < 3) return;
            _running = true;
            PresentationPlayer.StartSequence(success =>
            {
                _running = false;
                if (!success) { _finished = true; Application.Quit(1); return; }
                if (Screen.width != width || Screen.height != height)
                {
                    _finished = true;
                    Debug.LogError("Window dimensions changed during presentation sequence.");
                    Application.Quit(1);
                    return;
                }
                Debug.Log($"Presentation resize lifecycle PASSED: stage={_stage}, size={width}x{height}, 45 validated frames.");
                _stage++; _requested = false; _completedFrame = Time.frameCount;
            });
        }
        catch (Exception exception)
        {
            _finished = true;
            Debug.LogException(exception);
            Application.Quit(1);
        }
    }
}
