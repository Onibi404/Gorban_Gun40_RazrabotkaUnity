using UnityEngine;

/// <summary>Unit orders shared by player soldiers and AI-controlled opponents.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(BaseUnit))]
public sealed class CharacterBehaviour : MonoBehaviour
{
    private BaseUnit unit;
    private BaseAttacker attacker;
    private void Awake()
    {
        unit = GetComponent<BaseUnit>();
        attacker = GetComponent<BaseAttacker>();
    }

    public bool CanAct => unit != null && !unit.isDead;

    public void MoveTo(Vector3 destination)
    {
        if (CanAct) unit.Move(destination);
    }

    public void Stop()
    {
        if (CanAct) unit.Stop();
    }

    public void Attack(IAttackable target)
    {
        if (CanAct && attacker != null && target != null)
            attacker.Attack(target);
    }

    public void PatrolTo(Vector3 destination)
    {
        if (CanAct && attacker != null)
            attacker.Patrol(destination);
    }
}
