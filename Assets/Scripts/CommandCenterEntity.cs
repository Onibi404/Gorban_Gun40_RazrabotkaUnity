using UnityEngine;
using UnityEngine.Events;

/// <summary>Receives metal delivered by friendly units at the command post.</summary>
[DisallowMultipleComponent]
public sealed class CommandCenterEntity : MonoBehaviour
{
    [SerializeField, Min(0)] private int depositedMetal;
    [SerializeField] private UnityEvent onResourcesReceived;

    public int DepositedMetal => depositedMetal;

    public void AcceptDelivery(int amount)
    {
        if (amount <= 0) return;
        depositedMetal += amount;
        onResourcesReceived?.Invoke();
    }
}
