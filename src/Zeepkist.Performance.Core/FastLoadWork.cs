using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace ZeepCentraal.Optikist;

public sealed class FastLoadWorkers
{
    private readonly SemaphoreSlim _slots;
    public FastLoadWorkers(int processorCount)
        => _slots = new SemaphoreSlim(FastGameLoadPolicy.ParserWorkerCount(processorCount));

    public async Task<T> RunAsync<T>(Func<T> work, CancellationToken token)
    {
        await _slots.WaitAsync(token).ConfigureAwait(false);
        try { return await Task.Run(work, token).ConfigureAwait(false); }
        finally { _slots.Release(); }
    }

    // The catalog has one sequential disk reader; it shares CPU capacity with adventure parsing.
    public void Run(Action work, CancellationToken token)
    {
        _slots.Wait(token);
        try { token.ThrowIfCancellationRequested(); work(); }
        finally { _slots.Release(); }
    }
}

public static class FastLoadLabel
{
    public const int MaximumLength = 26;
    private static readonly char[] LineSeparators = { '\r', '\n', '\t', '\u2028', '\u2029' };
    public static string Fit(string value, int limit = MaximumLength)
    {
        var result = new StringBuilder();
        TextElementEnumerator elements = StringInfo.GetTextElementEnumerator(value ?? string.Empty);
        int count = 0;
        while (count < limit && elements.MoveNext())
        {
            string element = elements.GetTextElement();
            if (element.IndexOfAny(LineSeparators) >= 0)
                element = " ";
            result.Append(element);
            count++;
        }
        return result.ToString().Trim();
    }

    public static string Count(string label, int current, int total)
    {
        if (total <= 0 || current >= total) return string.Empty;
        string suffix = " (" + Compact(current) + "/" + Compact(total) + ")";
        return Fit(label, MaximumLength - suffix.Length) + suffix;
    }

    private static string Compact(int number)
    {
        number = Math.Max(0, number);
        if (number < 10000) return number.ToString(CultureInfo.InvariantCulture);
        if (number < 1000000) return (number / 1000d).ToString("0.#", CultureInfo.InvariantCulture) + "k";
        return (number / 1000000d).ToString("0.#", CultureInfo.InvariantCulture) + "m";
    }
}

public sealed class FastLoadFrameBudget
{
    public const double BudgetMilliseconds = 25;
    private int _frame = -1;
    private double _started;
    public double Elapsed { get; private set; }
    public bool IsExpired(int frame, double milliseconds)
    {
        if (_frame != frame) { _frame = frame; _started = milliseconds; }
        Elapsed = Math.Max(0, milliseconds - _started);
        return Elapsed >= BudgetMilliseconds;
    }
}

public sealed class FastLoadJsonResult<T> where T : class, new()
{
    public T Value { get; }
    public List<string> Errors { get; }
    public bool Failed { get; }
    private FastLoadJsonResult(T value, List<string> errors, bool failed)
    { Value = value; Errors = errors; Failed = failed; }

    public static FastLoadJsonResult<T> Parse(string text)
    {
        var errors = new List<string>();
        var settings = new JsonSerializerSettings { MissingMemberHandling = MissingMemberHandling.Error };
        settings.Error = (_, args) => { errors.Add(args.ErrorContext.Error.Message); args.ErrorContext.Handled = true; };
        T? parsed = JsonConvert.DeserializeObject<T>(text, settings);
        return new FastLoadJsonResult<T>(parsed ?? new T(), errors, parsed == null);
    }
}
