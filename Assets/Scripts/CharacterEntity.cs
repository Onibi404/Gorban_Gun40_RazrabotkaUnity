using UnityEngine;
using UnityEngine.Events;

/// <summary>Exposes health and damage operations for a unit or an enemy.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(BaseUnit))]
public sealed class CharacterEntity : MonoBehaviour
{
    [SerializeField] private UnityEvent onHealthChanged;
    [SerializeField] private UnityEvent onDeath;
    private BaseUnit unit;
    private int lastHealth;
    private bool deathNotified;

    public int Health => unit != null ? unit.CurrentHealth : 0;
    public int MaxHealth => unit != null ? unit.MaxHealth : 0;
    public bool IsDead => unit == null || unit.isDead;

    private void Awake()
    {
        unit = GetComponent<BaseUnit>();
        lastHealth = Health;
        deathNotified = IsDead;
    }

    private void LateUpdate()
    {
        if (unit == null) return;
        if (unit.CurrentHealth != lastHealth)
        {
            lastHealth = unit.CurrentHealth;
            onHealthChanged?.Invoke();
        }
        if (!deathNotified && unit.isDead)
        {
            deathNotified = true;
            onDeath?.Invoke();
        }
    }

    public void ApplyDamage(int amount)
    {
        if (unit != null && amount > 0 && !unit.isDead)
            unit.ApplyDamage(amount);
    }

    public void Heal(int amount)
    {
        if (unit != null && amount > 0 && !unit.isDead)
            unit.Heal(amount);
    }
}
