using TECS.Resources;
using TECS.Systems;

namespace TECS.States;
public class StateRegistry : IResource
{
    internal readonly List<IStateManager> Managers = new();

    public void AddManager(IStateManager manager)
    {
        if (!Managers.Contains(manager))
        {
            Managers.Add(manager);
        }
    }
}
