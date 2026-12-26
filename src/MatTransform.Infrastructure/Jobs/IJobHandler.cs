using MatTransform.Core.Jobs;

namespace MatTransform.Infrastructure.Jobs;

/// <summary>Does the jobs of one kind. It is made anew for each job, with a database context of its own.</summary>
internal interface IJobHandler
{
    string Kind { get; }

    string Lane { get; }

    /// <summary>When <paramref name="cancel"/> comes, the program stops or somebody else has the job by now: then nothing more may happen.</summary>
    Task RunAsync(Job job, CancellationToken cancel);

    /// <summary>What to do after an error: wait so long and try again, or nothing to give up. What the handler changes in the database is saved together with that.</summary>
    Task<TimeSpan?> FailAsync(Job job, Exception error);
}
