/// <summary>
/// Lets a counter-capable boss reserve an open window when a valid counter skill
/// starts. The actual crowd-control hit still decides success later.
/// </summary>
public interface ICounterWindowReceiver
{
    bool TryReserveCounter();
}
