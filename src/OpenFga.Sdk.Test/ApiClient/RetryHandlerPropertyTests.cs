using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using OpenFga.Sdk.ApiClient;
using OpenFga.Sdk.Client.Model;
using OpenFga.Sdk.Constants;
using System;
using System.Globalization;
using System.Net.Http;
using Xunit;

namespace OpenFga.Sdk.Test.ApiClient;

/// <summary>
/// Property-based tests for how <see cref="RetryHandler"/> handles the server-controlled Retry-After header.
/// </summary>
public class RetryHandlerPropertyTests {
    private const int MaxDelayMs = FgaConstants.MaxBackoffTimeInSec * 1000;

    private static readonly Arbitrary<int> Attempts = Gen.Choose(0, 14).ToArbitrary();
    private static readonly Arbitrary<int> MinWaits = Gen.Choose(1, 5_000).ToArbitrary();

    private static RetryHandler CreateHandler(int minWaitInMs) =>
        new(new RetryParams { MaxRetry = 15, MinWaitInMs = minWaitInMs });

    private static HttpResponseMessage RetryAfter(string value) {
        var response = new HttpResponseMessage();
        response.Headers.TryAddWithoutValidation("Retry-After", value);
        return response;
    }

    [Property]
    public Property CalculateDelay_AnyRetryAfterValue_IsPositiveAndAtMost120Seconds() =>
        Prop.ForAll(ArbMap.Default.ArbFor<string>(), Attempts, MinWaits, (value, attempt, minWait) => {
            var handler = CreateHandler(minWait);
            using var response = RetryAfter(value);

            var parsed = handler.ParseRetryAfterFromHeaders(response.Headers);
            var delay = handler.CalculateDelayFromHeaders(response.Headers, attempt);

            Assert.True(parsed is null or (>= 1 and <= 1800), $"Retry-After parsed as {parsed}");
            Assert.True(delay > TimeSpan.Zero, $"Delay {delay} is not positive");
            Assert.True(delay <= TimeSpan.FromMilliseconds(MaxDelayMs), $"Delay {delay} exceeds the cap");
        });

    [Property]
    public Property CalculateDelay_DeltaSecondsRetryAfter_IsUsedUpToMaxBackoffFrom1To1800SecondsOtherwiseBackoff() =>
        Prop.ForAll(Gen.Choose(-3_600, 3_600).ToArbitrary(), Attempts, MinWaits, (seconds, attempt, minWait) => {
            using var response = RetryAfter(seconds.ToString(CultureInfo.InvariantCulture));
            var delay = CreateHandler(minWait).CalculateDelayFromHeaders(response.Headers, attempt);

            if (seconds is >= 1 and <= 1800) {
                Assert.Equal(TimeSpan.FromSeconds(Math.Min(seconds, FgaConstants.MaxBackoffTimeInSec)), delay);
            }
            else {
                Assert.InRange(delay.TotalMilliseconds,
                    Math.Min(Math.Pow(2, attempt) * minWait, MaxDelayMs),
                    Math.Min(Math.Pow(2, attempt + 1) * minWait, MaxDelayMs));
            }
        });

    // An HTTP-date has whole-second precision and time passes before the parser reads the clock, so the
    // parser sees a delay of at least offset - 1 - elapsed seconds. Offsets whose window could cross
    // the 1-1800s edges are not asserted.
    [Property]
    public Property ParseRetryAfter_HttpDate_IsHonouredOnlyUpTo30MinutesAhead() =>
        Prop.ForAll(Gen.OneOf(Gen.Choose(-86_400, 0), Gen.Choose(1, 1_800), Gen.Choose(1_801, 86_400)).ToArbitrary(), offset => {
            var start = DateTimeOffset.UtcNow;
            using var response = RetryAfter(start.AddSeconds(offset).ToString("r", CultureInfo.InvariantCulture));

            var parsed = CreateHandler(100).ParseRetryAfterFromHeaders(response.Headers);

            var shortest = offset - 1 - (int)Math.Ceiling((DateTimeOffset.UtcNow - start).TotalSeconds);
            if (offset <= 0 || shortest > 1_800) {
                Assert.Null(parsed);
            }
            else if (shortest >= 1 && offset <= 1_800) {
                Assert.NotNull(parsed);
                Assert.InRange(parsed.Value, shortest, offset);
            }
        });
}