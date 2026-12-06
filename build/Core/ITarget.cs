namespace AI.Assist.Build.Core;

/// <summary>One step of the local and CI build. A target returns its result; the root prints it.</summary>
interface ITarget<T>
{
    Task<T> RunAsync(CancellationToken cancellationToken);
}
