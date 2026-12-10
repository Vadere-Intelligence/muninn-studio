using Muninn.Core.Looks;
using Muninn.Core.Model;

namespace Muninn.Core.Directing;

public static partial class Director
{
    /// <summary>
    /// «Fotos en 3D automáticas» as a step after the film is made: the scenes whose depth has a clear foreground become 3D photos (see <see cref="Depth3dDirector"/>).
    /// With <paramref name="enabled"/> false (the default of every film) the project is returned as it is, so nothing changes unless the setting is on.
    /// </summary>
    public static Project ProposeDepth3d(Project project, bool enabled, Func<string, Depth3dFacts?> factsOf)
    {
        return enabled ? Depth3dDirector.Apply(project, true, factsOf) : project;
    }
}
