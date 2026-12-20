using System;
using UnityEngine;
using Xunit;

public sealed class DrawPlayersIndicator { }
public sealed class LEV_SliderHandleSize { }
public sealed class BoolReference { public bool Value = true; }
namespace TMPro { public sealed class TextMeshProUGUI { public string text = ""; } }
namespace I2.Loc { public static class LocalizationManager { public static string CurrentLanguage = "en"; } }
namespace ZeepkistClient { public static class ZeepkistNetwork { public static bool IsConnected; } }

namespace UnityEngine
{
    public readonly struct Vector2
    {
        public readonly float x, y;
        public Vector2(float x, float y) { this.x = x; this.y = y; }
    }
    public sealed class RectTransform
    {
        public Vector2 sizeDelta;
        public Vector3[]? Buffer;
        public float Height;
        public void GetWorldCorners(Vector3[] buffer)
        {
            Buffer = buffer;
            buffer[1].y = -1;
            buffer[3].y = Height - 1;
        }
    }
}

namespace ZeepCentraal.Optikist.Tests
{
    [Collection("Runtime patches")]
    public sealed class InterfaceTests : IDisposable
    {
        private readonly bool _active = PerformanceRuntime.Active;
        private readonly PerformanceOptions _previous = PerformanceRuntime.Options;

        public InterfaceTests()
        {
            PerformanceRuntime.Active = true;
            PerformanceRuntime.Options = new PerformanceOptions();
        }

        public void Dispose()
        {
            PerformanceRuntime.Active = _active;
            PerformanceRuntime.Options = _previous;
            ZeepkistClient.ZeepkistNetwork.IsConnected = false;
            I2.Loc.LocalizationManager.CurrentLanguage = "en";
        }

        [Fact]
        public void WarmSliderUpdatesAllocateNoManagedArrays()
        {
            var slider = new LEV_SliderHandleSize();
            var knob = new RectTransform { Height = 5 };
            for (int i = 0; i < 100; i++) InterfacePatches.SliderPrefix(slider, knob);
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++)
            {
                knob.Height = i + 1;
                InterfacePatches.SliderPrefix(slider, knob);
            }
            long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            Assert.Equal(0L, bytes);
            Assert.Equal(1000, knob.sizeDelta.x);
        }

        [Fact]
        public void SliderReusesOnlyItsOwnBufferAndRespondsToResizing()
        {
            var slider = new LEV_SliderHandleSize();
            var knob = new RectTransform { Height = 5 };
            Assert.False(InterfacePatches.SliderPrefix(slider, knob));
            var first = knob.Buffer;
            Assert.Equal(5, knob.sizeDelta.x);
            knob.Height = 8;
            Assert.False(InterfacePatches.SliderPrefix(slider, knob));
            Assert.Same(first, knob.Buffer);
            Assert.Equal(8, knob.sizeDelta.x);
            Assert.False(InterfacePatches.SliderPrefix(new LEV_SliderHandleSize(), knob));
            Assert.NotSame(first, knob.Buffer);
            PerformanceRuntime.Active = false;
            Assert.True(InterfacePatches.SliderPrefix(slider, knob));
        }

        [Fact]
        public void HintRefreshesOnConnectionVisibilityLanguageAndExternalTextChanges()
        {
            var hud = new DrawPlayersIndicator();
            var text = new TMPro.TextMeshProUGUI();
            var cars = new BoolReference { Value = false };
            var names = new BoolReference { Value = false };
            var chat = new BoolReference { Value = false };
            bool Update()
            {
                bool run = InterfacePatches.IndicatorPrefix(hud, text, cars, names, chat, out bool state);
                if (run) text.text = "translated";
                InterfacePatches.IndicatorPostfix(hud, text, state);
                return run;
            }
            Assert.True(Update());
            Assert.False(Update());
            ZeepkistClient.ZeepkistNetwork.IsConnected = true;
            Assert.True(Update());
            Assert.False(Update());
            cars.Value = true;
            Assert.True(Update());
            names.Value = true;
            Assert.True(Update());
            I2.Loc.LocalizationManager.CurrentLanguage = "nl";
            Assert.True(Update());
            Assert.False(Update());
            text.text = "changed";
            Assert.True(Update());
            chat.Value = true;
            Assert.True(Update());
            Assert.False(Update());
            PerformanceRuntime.Active = false;
            Assert.True(Update());
        }
    }
}
