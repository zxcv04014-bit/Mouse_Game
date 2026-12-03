using UnityEngine;

namespace CerberusBoss
{
    /// <summary>
    /// One damage zone on the boss (a head, the body or a leg). Built at runtime by CerberusChainEncounter.
    /// The team's weapon code finds it on what it hit (server side) and calls TryMelee / TryArrow;
    /// the encounter turns that into boss damage (head hits are worth more).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CerberusHitbox : MonoBehaviour
    {
        public CerberusChainEncounter encounter;
        public bool isHead;
        [Tooltip("0 = left head, 1 = middle head, 2 = right head, -1 = body / leg.")]
        public int head = -1;

        /// <summary>Boss root: weapon line-of-sight checks ignore the whole boss.</summary>
        public Transform Root => encounter ? encounter.BossTransform : transform;

        /// <summary>Server: a sword or hammer swing touched this zone.</summary>
        public bool TryMelee(NetworkMousePlayer attacker, bool hammer, int strikeStep)
        {
            if (!encounter || !attacker) return false;
            var kind = hammer ? (strikeStep >= 3 ? CerberusChainEncounter.HitKind.HammerFinisher : CerberusChainEncounter.HitKind.Hammer)
                              : CerberusChainEncounter.HitKind.Sword;
            return encounter.ServerHit(attacker, kind, this);
        }

        /// <summary>Server: an arrow struck this zone.</summary>
        public bool TryArrow(NetworkMousePlayer attacker)
        {
            if (!encounter || !attacker) return false;
            return encounter.ServerHit(attacker, CerberusChainEncounter.HitKind.Arrow, this);
        }
    }
}
