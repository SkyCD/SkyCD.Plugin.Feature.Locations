using Avalonia.Headless;
using Xunit;

// Headless sessions share Avalonia's render loop, which belongs to one dispatcher thread.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

// The editor posts connectivity changes from a background thread, so the dispatcher has to outlive a
// single test: per-test isolation resets it while one of those posts is still queued.
[assembly: AvaloniaTestIsolation(AvaloniaTestIsolationLevel.PerAssembly)]
