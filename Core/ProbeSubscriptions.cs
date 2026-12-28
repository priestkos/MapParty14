namespace MapParty14.Core;

internal sealed class ProbeSubscriptions
{
    private readonly List<Action> removers = [];

    public void Attach(Action add, Action remove)
    {
        // An event accessor can throw after installing its handler.
        removers.Add(remove);
        add();
    }

    public void Detach(List<Exception> errors)
    {
        for (var i = removers.Count - 1; i >= 0; i--)
        {
            try
            {
                removers[i]();
                removers.RemoveAt(i);
            }
            catch (Exception e) { errors.Add(e); }
        }
    }
}
