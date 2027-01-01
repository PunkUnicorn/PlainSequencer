using Xunit;

namespace TestsOpen
{
    /// <summary>
    /// For tests with time limits that a busy computer could go over. xUnit runs them by themselves, after all of the others
    /// </summary>
    [CollectionDefinition(Name, DisableParallelization = true)]
    public class OneAtATime
    {
        public const string Name = "One at a time";
    }
}
