using System;
using UnityEngine;

public enum MonkElement
{
    None = 0,
    Lightning = 1,
    Ice = 2,
}

/// <summary>
/// Owns the Monk's currently selected combat element. Each successful RMB
/// rush alternates Lightning and Ice; consumers such as LMB and E can read
/// CurrentElement without depending on the rush implementation.
/// </summary>
[DisallowMultipleComponent]
public sealed class MonkElementSelection : MonoBehaviour
{
    [SerializeField] MonkElement initialElement = MonkElement.None;

    public event Action<MonkElement, MonkElement> ElementChanged;

    public MonkElement CurrentElement { get; private set; }
    public MonkElement NextElement =>
        CurrentElement == MonkElement.Lightning
            ? MonkElement.Ice
            : MonkElement.Lightning;
    public int SelectionCount { get; private set; }
    public bool HasSelectedElement =>
        CurrentElement != MonkElement.None;

    void Awake()
    {
        CurrentElement = IsSelectable(initialElement)
            ? initialElement
            : MonkElement.None;
    }

    public MonkElement SelectNextElement()
    {
        SelectElement(NextElement);
        return CurrentElement;
    }

    public bool SelectElement(MonkElement element)
    {
        if (!IsSelectable(element) || element == CurrentElement)
            return false;

        MonkElement previous = CurrentElement;
        CurrentElement = element;
        SelectionCount++;
        ElementChanged?.Invoke(previous, CurrentElement);
        return true;
    }

    public void ResetSelection()
    {
        if (CurrentElement == MonkElement.None)
            return;

        MonkElement previous = CurrentElement;
        CurrentElement = MonkElement.None;
        ElementChanged?.Invoke(previous, CurrentElement);
    }

    static bool IsSelectable(MonkElement element)
    {
        return
            element == MonkElement.Lightning ||
            element == MonkElement.Ice;
    }
}
