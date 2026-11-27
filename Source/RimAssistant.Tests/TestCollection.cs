using Xunit;

// Disable test parallelization across all test classes to prevent race conditions on static buffers (AgentLog, ChatBuffer).
[assembly: CollectionBehavior(DisableTestParallelization = true)]
