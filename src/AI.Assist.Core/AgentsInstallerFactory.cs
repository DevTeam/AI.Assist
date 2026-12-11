using AI.Assist.Abstractions;

namespace AI.Assist.Core;

/// <summary>
/// Creates an installer for one repository. An installer is bound to a root, and a root is a value of a
/// command rather than a dependency of the services of the map, so the composition can only provide a
/// factory and not the installer itself.
/// </summary>
public sealed class AgentsInstallerFactory : IAgentsInstallerFactory
{
    private readonly IMapPaths _paths;
    private readonly IHashing _hashing;
    private readonly INdJson _ndJson;

    public AgentsInstallerFactory(IMapPaths paths, IHashing hashing, INdJson ndJson)
    {
        _paths = paths;
        _hashing = hashing;
        _ndJson = ndJson;
    }

    public IAgentsInstaller Create(string repositoryRoot) =>
        new AgentsInstaller(_paths, _hashing, _ndJson, repositoryRoot);
}
