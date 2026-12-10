namespace Core.Runner.State;

public record RunnerState(string Name, IPlayableGameElement Element, GameState State, Action? Activate = null)
{
    // Settable so a state can swap in a fresh game (for example on Play Again).
    public IPlayableGameElement Element { get; set; } = Element;

    private readonly List<Transition> transitions = new();
    
    public RunnerState AddTransition(RunnerState target, Func<IPlayableGameElement, bool> when, Action? onTransition = null)
    {
        transitions.Add(new Transition(target, when, onTransition));
        return this;
    }

    public RunnerState TryTransition()
    {
        var transition = this.transitions.FirstOrDefault(x => x.When(this.Element));
        if (transition == null) return this;
        var target = transition.Target;
        Console.WriteLine($"{Name} => {target.Name}");
        transition.OnTransition?.Invoke();
        target.Activate?.Invoke();
        return target;
    }
}
