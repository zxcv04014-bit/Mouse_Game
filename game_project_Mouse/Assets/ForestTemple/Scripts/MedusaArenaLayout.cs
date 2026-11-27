using UnityEngine;

namespace ForestTemple
{
    /// <summary>
    /// Layout points for the Medusa fight: the dais she gazes from (phases 1 and 3), the loop she roams in phase 2,
    /// and the snake burrows her minions crawl out of.
    /// </summary>
    public sealed class MedusaArenaLayout : MonoBehaviour
    {
        [SerializeField] private Transform daisSpot;
        [SerializeField] private Transform[] roamPath = new Transform[0];
        [SerializeField] private Transform[] snakeBurrows = new Transform[0];
        [SerializeField] private MedusaMirror[] mirrors = new MedusaMirror[0];
        [SerializeField] private MedusaCoverPillar[] cover = new MedusaCoverPillar[0];

        public Transform DaisSpot => daisSpot;
        public Transform[] RoamPath => roamPath;
        public Transform[] SnakeBurrows => snakeBurrows;
        public MedusaMirror[] Mirrors => mirrors;
        public MedusaCoverPillar[] Cover => cover;

        private void OnDrawGizmos()
        {
            Gizmos.color = new Color(.4f, 1f, .6f, .8f);
            for (int i = 0; i < roamPath.Length; i++)
                if (roamPath[i] && roamPath[(i + 1) % roamPath.Length])
                    Gizmos.DrawLine(roamPath[i].position + Vector3.up * .2f, roamPath[(i + 1) % roamPath.Length].position + Vector3.up * .2f);
            if (daisSpot) Gizmos.DrawWireSphere(daisSpot.position, .6f);
            Gizmos.color = new Color(.9f, .3f, .3f, .8f);
            foreach (var b in snakeBurrows) if (b) Gizmos.DrawWireSphere(b.position, .5f);
        }
    }
}
