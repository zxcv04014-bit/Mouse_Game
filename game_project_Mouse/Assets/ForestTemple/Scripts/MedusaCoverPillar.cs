using UnityEngine;

namespace ForestTemple
{
    /// <summary>
    /// Cover in the Medusa arena: a broken column mice hide behind from her gaze. In the last phase her sweeping
    /// gaze breaks them one by one (Break, called on every client by the boss). Its collision is the box on this
    /// object, so breaking it opens the spot.
    /// </summary>
    public sealed class MedusaCoverPillar : MonoBehaviour
    {
        [SerializeField] private Renderer[] parts = new Renderer[0];
        [SerializeField] private Collider blocker;
        [SerializeField, Tooltip("Shown when broken (low rubble).")] private GameObject rubble;

        public bool IsBroken { get; private set; }
        public Bounds Bounds => blocker ? blocker.bounds : new Bounds(transform.position, Vector3.one);

        public void Break()
        {
            if (IsBroken) return;
            IsBroken = true;
            foreach (var r in parts) if (r) r.enabled = false;
            if (blocker) blocker.enabled = false;
            if (rubble) rubble.SetActive(true);
        }
    }
}
