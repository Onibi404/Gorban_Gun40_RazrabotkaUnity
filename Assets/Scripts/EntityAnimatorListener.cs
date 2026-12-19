using UnityEngine;
using UnityEngine.Events;

/// <summary>Reports attack and death animation state transitions without replacing the animator.</summary>
[DisallowMultipleComponent]
public sealed class EntityAnimatorListener : MonoBehaviour
{
    [SerializeField] private Animator observedAnimator;
    [SerializeField] private UnityEvent onAttackStarted;
    [SerializeField] private UnityEvent onDeathStarted;
    private bool attackActive;
    private bool deathActive;

    private void Awake()
    {
        if (observedAnimator == null)
            observedAnimator = GetComponentInChildren<Animator>(true);
    }

    private void Update()
    {
        if (observedAnimator == null || observedAnimator.layerCount == 0) return;
        AnimatorStateInfo state = observedAnimator.GetCurrentAnimatorStateInfo(0);
        bool attack = state.IsName("Attack") || state.IsTag("Attack");
        bool death = state.IsName("Death") || state.IsName("Die") || state.IsTag("Death");

        if (attack && !attackActive) onAttackStarted?.Invoke();
        if (death && !deathActive) onDeathStarted?.Invoke();
        attackActive = attack;
        deathActive = death;
    }
}
