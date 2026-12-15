using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;

namespace BookActivity.Domain.Test.Performance;

internal sealed class AdRouteMetrics
{
    private readonly ConcurrentQueue<(string Step, int Status, double Ms, string Error)> _samples = new();

    public async Task<bool> Measure(string step, Func<Task<HttpResponseMessage>> request,
        Func<HttpResponseMessage, Task> validate = null, HttpStatusCode expectedStatus = HttpStatusCode.OK)
    {
        var status = 0;
        string error = null;
        var start = Stopwatch.GetTimestamp();
        double? elapsed = null;
        try
        {
            using var response = await request();
            elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            status = (int)response.StatusCode;
            if (response.StatusCode != expectedStatus)
            {
                throw new InvalidDataException($"Expected HTTP {(int)expectedStatus}, received {status}.");
            }

            if (validate != null)
            {
                await validate(response);
            }

            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
        finally
        {
            _samples.Enqueue((step, status, elapsed ?? Stopwatch.GetElapsedTime(start).TotalMilliseconds, error));
        }
    }

    public void ReportAndCheck(bool allowAccountLimits)
    {
        foreach (var group in _samples.GroupBy(s => s.Step).OrderBy(g => g.Key))
        {
            var success = group.Where(s => s.Error == null).Select(s => s.Ms).Order().ToArray();
            var p95 = success.Length == 0 ? "n/a" : success[(int)Math.Ceiling(success.Length * .95) - 1].ToString("F1");
            var statuses = group.GroupBy(s => s.Status).OrderBy(g => g.Key).Select(g => $"{g.Key}={g.Count()}");
            var attempts = group.Count();
            TestContext.Progress.WriteLine($"{group.Key,-10} count={attempts} errors={attempts - success.Length}" +
                $" p95_ok_ms={p95} status=[{string.Join(", ", statuses)}]");
        }

        var unexpected = _samples.Where(s => s.Error != null &&
            !(allowAccountLimits && s.Status == (int)HttpStatusCode.TooManyRequests && s.Step is "signup" or "login"));
        Assert.That(unexpected.Select(s => $"{s.Step} ({s.Status}): {s.Error}").Distinct(), Is.Empty);
        if (allowAccountLimits)
        {
            Assert.That(_samples.Any(s => s.Status == (int)HttpStatusCode.TooManyRequests), Is.True,
                "The single-source peak should reach the account limit within a minute.");
        }
    }
}
