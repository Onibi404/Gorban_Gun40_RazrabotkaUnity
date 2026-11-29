using System;
using Behaviours;
using JetBrains.Annotations;
using Netologia.Behaviours;
using Netologia.TowerDefence;
using Netologia.TowerDefence.Behaviors;
using Netologia.TowerDefence.Settings;
using UnityEngine;
using Zenject;

namespace Netologia.Systems
{
	public class UnitSystem : GameObjectPoolContainer<Unit>, Director.IManualUpdate
	{
		private Director _director;					//injected
		private EffectSystem _effects;				//injected
		private Constants _constants;				//injected
		private Vector3[] _path;					//injected

		[SerializeField, Min(0.01f)]
		private float _arrivalDistance = 0.1f;

		public event Action<int> OnDespawnUnitHandler;

		[CanBeNull]
		public Unit FindTarget(in Vector3 position, float range)
		{
			range *= range;
			var target = default(Unit);
			foreach (var pair in this)
			{
				foreach (var unit in pair)
				{
					var distance = Vector3.SqrMagnitude(unit.transform.position - position);
					if (distance < range)
						(range, target) = (distance, unit);
				}
			}

			return target;
		}

        public void ManualUpdate()
        {
            float delta = TimeManager.DeltaTime;
            float now = TimeManager.Time;
            foreach (var pair in this)
            {
                foreach (var unit in pair)
                {
                    if (unit.CurrentHealth <= 0)
                    {
                        DespawnUnit(unit, unit.transform.position);
                        continue;
                    }

                    // Fire damage is based on maximum HP and active stacks.
                    unit.CurrentHealth -= unit.Stats.Health * _constants.FireDebuffDamageMult
                        * unit.CountEffect(ElementalType.Fire) * delta;
                    unit.TryRemoveEffect(now, ElementalType.Fire);
                    unit.TryRemoveEffect(now, ElementalType.Ice);

                    if (unit.CurrentHealth <= 0)
                    {
                        DespawnUnit(unit, unit.transform.position);
                        continue;
                    }

                    if (unit.PathIndex >= _path.Length)
                    {
                        ReachCastle(unit);
                        if (!TimeManager.IsGame) return;
                        continue;
                    }

                    Vector3 target = _path[unit.PathIndex];
                    unit.FlipByDirection(target.x - unit.transform.position.x);
                    unit.transform.position = Vector3.MoveTowards(
                        unit.transform.position, target, unit.MoveSpeed * delta);

                    if (Vector3.SqrMagnitude(unit.transform.position - target) <= _arrivalDistance)
                    {
                        unit.PathIndex++;
                        if (unit.PathIndex >= _path.Length)
                        {
                            ReachCastle(unit);
                            if (!TimeManager.IsGame) return;
                        }
                    }
                }
            }
        }

        private void ReachCastle(Unit unit)
        {
            ReturnUnit(unit);
            _director.AddPlayerDamage(_constants.UnitDamage);
        }

        private void ReturnUnit(Unit unit)
        {
            OnDespawnUnitHandler?.Invoke(unit.ID);
            this[unit.Ref].ReturnElement(unit.ID);
        }

        private void DespawnUnit(Unit unit, in Vector3 position)
        {
            if (unit.HasEffect)
            {
                var effect = _effects[unit.DieEffect].Get;
                effect.transform.position = position;
                effect.Play();
            }
            if (unit.HasSound)
                AudioManager.PlayHit(unit.DieSound);

            _director.AddMoney(unit.Stats.Cost);
            ReturnUnit(unit);
        }

		[Inject]
		private void Construct(EffectSystem effects, Director director, Constants constants, WaveController path)
		{
			(_effects, _director, _constants, _path) = (effects, director, constants, path.GetPath());
			_arrivalDistance *= _arrivalDistance;
			AwakeMethod = t => t.Constants = _constants;
		}
	}
}