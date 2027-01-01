using BookActivity.Common.Test;

[assembly: LevelOfParallelism(4)]
[assembly: Parallelizable(ParallelScope.Fixtures)]

[SetUpFixture]
public class TestRun
{
    [OneTimeTearDown]
    public Task DropTemplateAsync() => TestDatabase.DropTemplateAsync();
}
