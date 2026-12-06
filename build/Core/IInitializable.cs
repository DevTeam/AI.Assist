namespace AI.Assist.Build.Core;

/// <summary>A target registers its command while the root is being composed.</summary>
interface IInitializable
{
    // ReSharper disable once UnusedParameter.Global
    Task InitializeAsync(CancellationToken cancellationToken);
}
