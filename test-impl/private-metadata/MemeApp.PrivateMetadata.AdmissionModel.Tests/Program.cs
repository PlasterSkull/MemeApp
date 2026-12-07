// This is an executable specification of an invented model, not production
// authentication code or evidence that a real verifier has these properties.
await AdmissionModelTests.Run();

static class AdmissionModelTests
{
    public static async Task Run()
    {
        await AdmittedBeforeRevokeMayFinishAfterRevoke();
        await RejectedAfterRevoke();
        await UnavailableFailsWithoutMetadata();
        await CachedSuccessCannotBypassFreshAdmission();
        await CachedSuccessCannotReplaceFreshRead();
        Console.WriteLine("5 synthetic admission model tests passed.");
    }

    private static async Task AdmittedBeforeRevokeMayFinishAfterRevoke()
    {
        var fixture = new Fixture();
        var barrier = new AdmissionBarrier();
        var pending = fixture.Request(barrier);

        await barrier.Admitted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        fixture.Revoke();
        Equal(0, fixture.ReadCount, "read is held until after revoke");
        barrier.Continue.TrySetResult();

        var result = await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Equal(Outcome.Success, result.Outcome, "already admitted request");
        Equal("synthetic-v1", result.Metadata, "admitted request may finish");
        Equal(1, fixture.ReadCount, "admitted request performs a read");
    }

    private static async Task RejectedAfterRevoke()
    {
        var fixture = new Fixture();
        fixture.Revoke();
        var result = await fixture.Request();
        Failure(result, Outcome.Unauthenticated);
        Equal(1, fixture.AdmissionCount, "fresh admission attempted");
        Equal(0, fixture.ReadCount, "rejected request does not read");
    }

    private static async Task UnavailableFailsWithoutMetadata()
    {
        var fixture = new Fixture { VerifierAvailable = false };
        Failure(await fixture.Request(), Outcome.Unavailable);
        Equal(1, fixture.AdmissionCount, "unavailable verifier was consulted");
        Equal(0, fixture.ReadCount, "unavailable verifier prevents read");
    }

    private static async Task CachedSuccessCannotBypassFreshAdmission()
    {
        var fixture = new Fixture();
        Equal(Outcome.Success, (await fixture.Request()).Outcome, "warm cache");
        Equal("synthetic-v1", fixture.CachedMetadata, "cache is warm");
        fixture.VerifierAvailable = false;
        Failure(await fixture.Request(), Outcome.Unavailable);
        fixture.VerifierAvailable = true;
        fixture.Revoke();
        Failure(await fixture.Request(), Outcome.Unauthenticated);
        Equal(3, fixture.AdmissionCount, "every request verifies");
        Equal(1, fixture.ReadCount, "failed admissions cannot read or return cache");
    }

    private static async Task CachedSuccessCannotReplaceFreshRead()
    {
        var fixture = new Fixture();
        Equal("synthetic-v1", (await fixture.Request()).Metadata, "first read");
        fixture.StoredMetadata = "synthetic-v2";
        Equal("synthetic-v2", (await fixture.Request()).Metadata, "retry reads current data");
        fixture.StoreAvailable = false;
        Failure(await fixture.Request(), Outcome.Unavailable);
        Equal(3, fixture.AdmissionCount, "retry admissions");
        Equal(3, fixture.ReadCount, "each admitted retry attempts a fresh read");
    }

    private static void Failure(Result result, Outcome expected)
    {
        Equal(expected, result.Outcome, "failure category");
        Equal<string?>(null, result.Metadata, "failure contains no metadata");
    }

    private static void Equal<T>(T expected, T actual, string message)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{message}: expected {expected}, got {actual}");
    }
}

enum Outcome { Success, Unauthenticated, Unavailable }

sealed record Result(Outcome Outcome, string? Metadata = null);

sealed class AdmissionBarrier
{
    public TaskCompletionSource Admitted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
}

// The lock supplies the model's assumed single linearization point. It says
// nothing about the ordering, availability or safety of a real verifier.
sealed class Fixture
{
    private readonly object gate = new();
    private bool revoked;

    public bool VerifierAvailable { get; set; } = true;
    public bool StoreAvailable { get; set; } = true;
    public string StoredMetadata { get; set; } = "synthetic-v1";
    public string? CachedMetadata { get; private set; }
    public int AdmissionCount { get; private set; }
    public int ReadCount { get; private set; }

    public void Revoke()
    {
        lock (gate)
            revoked = true;
    }

    public async Task<Result> Request(AdmissionBarrier? barrier = null)
    {
        Outcome admission;
        lock (gate)
        {
            AdmissionCount++;
            admission = !VerifierAvailable ? Outcome.Unavailable
                : revoked ? Outcome.Unauthenticated : Outcome.Success;
        }

        if (admission != Outcome.Success)
            return new Result(admission);

        if (barrier is not null)
        {
            barrier.Admitted.TrySetResult();
            await barrier.Continue.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }

        ReadCount++;
        if (!StoreAvailable)
            return new Result(Outcome.Unavailable);

        var current = StoredMetadata;
        CachedMetadata = current;
        return new Result(Outcome.Success, current);
    }
}
