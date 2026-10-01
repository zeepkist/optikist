using System;

namespace ZeepCentraal.Optikist;

// Mirrors LoadIntroScene2's frame-based sequence without depending on Unity objects.
public sealed class BootPreloadSequence
{
    public BootPreloadSequence(int step = 0, int waitCounter = -1)
    {
        Step = step;
        WaitCounter = waitCounter;
    }

    public int Step { get; private set; }
    public int WaitCounter { get; private set; }
    public int CompletedFrames { get; private set; }
    public bool Ready => CompletedFrames > 4;

    public int Tick(int objectCount, int waitFrames)
    {
        if (objectCount < 0) throw new ArgumentOutOfRangeException(nameof(objectCount));
        int activate = -1;
        if (Step < objectCount)
        {
            if (WaitCounter < 0) WaitCounter = Math.Max(1, waitFrames);
            else if (WaitCounter > 0) WaitCounter--;
            else
            {
                activate = Step++;
                WaitCounter = -1;
            }
        }
        if (Step >= objectCount) CompletedFrames++;
        return activate;
    }
}
