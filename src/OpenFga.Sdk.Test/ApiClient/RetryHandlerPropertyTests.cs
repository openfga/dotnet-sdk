using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using OpenFga.Sdk.ApiClient;
using OpenFga.Sdk.Client.Model;
using System;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using Xunit;

namespace OpenFga.Sdk.Test.ApiClient;

/// <summary>
/// Property-based tests for how <see cref="RetryHandler"/> handles the server-controlled Retry-After header.
/// </summary>
public class RetryHandlerPropertyTests {
    private const int MaxDelayMs = 120_000;

    private static readonly Arbitrary<int> Attempts = Gen.Choose(0, 14).ToArbitrary();
    private static readonly Arbitrary<int> MinWaits = Gen.Choose(1, 5_000).ToArbitrary();

    private static RetryHandler CreateHandler(int minWaitInMs) =>
        new(new RetryParams { MaxRetry = 15, MinWaitInMs = minWaitInMs });

    private static HttpResponseHeaders RetryAfter(string value) {
        var headers = new HttpResponseMessage().Headers;
        headers.TryAddWithoutValidation("Retry-After", value);
        return headers;
    }

    [Property]
    public Property CalculateDelay_AnyRetryAfterValue_IsPositiveAndAtMost120Seconds() =>
        Prop.ForAll(ArbMap.Default.ArbFor<string>(), Attempts, MinWaits, (value, attempt, minWait) => {
            var handler = CreateHandler(minWait);
            var headers = RetryAfter(value);

            var parsed = handler.ParseRetryAfterFromHeaders(headers);
            var delay = handler.CalculateDelayFromHeaders(headers, attempt);

            Assert.True(parsed is null or (>= 1 and <= 1800), $"Retry-After parsed as {parsed}");
            Assert.True(delay > TimeSpan.Zero, $"Delay {delay} is not positive");
            Assert.True(delay <= TimeSpan.FromMilliseconds(MaxDelayMs), $"Delay {delay} exceeds the cap");
        });

    [Property]
    public Property CalculateDelay_DeltaSecondsRetryAfter_IsHonouredFrom1To1800SecondsOtherwiseBackoff() =>
        Prop.ForAll(Gen.Choose(-3_600, 3_600).ToArbitrary(), Attempts, MinWaits, (seconds, attempt, minWait) => {
            var delay = CreateHandler(minWait)
                .CalculateDelayFromHeaders(RetryAfter(seconds.ToString(CultureInfo.InvariantCulture)), attempt);

            if (seconds is >= 1 and <= 1800) {
                Assert.Equal(TimeSpan.FromSeconds(Math.Min(seconds, 120)), delay);
            }
            else {
                Assert.InRange(delay.TotalMilliseconds,
                    Math.Min(Math.Pow(2, attempt) * minWait, MaxDelayMs),
                    Math.Min(Math.Pow(2, attempt + 1) * minWait, MaxDelayMs));
            }
        });

    // HTTP-dates have whole-second precision, so offsets right at the edges of the accepted window
    // (1-2s and 1801-1802s ahead) depend on sub-second timing and are not generated.
    [Property]
    public Property ParseRetryAfter_HttpDate_IsHonouredOnlyUpTo30MinutesAhead() =>
        Prop.ForAll(Gen.OneOf(Gen.Choose(-86_400, 0), Gen.Choose(3, 1_800), Gen.Choose(1_803, 86_400)).ToArbitrary(), offset => {
            var date = DateTimeOffset.UtcNow.AddSeconds(offset).ToString("r", CultureInfo.InvariantCulture);

            var parsed = CreateHandler(100).ParseRetryAfterFromHeaders(RetryAfter(date));

            if (offset is >= 3 and <= 1_800) {
                Assert.NotNull(parsed);
                Assert.InRange(parsed.Value, offset - 2, offset);
            }
            else {
                Assert.Null(parsed);
            }
        });
}