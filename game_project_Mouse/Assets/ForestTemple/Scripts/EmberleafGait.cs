using UnityEngine;

namespace ForestTemple
{
    public sealed class EmberleafGait : MonoBehaviour
    {
        [SerializeField] private Animation visual;
        [SerializeField] private float referenceSpeed = 1.4f;
        [SerializeField, Min(1f)] private float followSharpness = 28f;

        private NetworkGrabbable grab;
        private AnimationState crawl;
        private Vector3 modelOffset;
        private Quaternion modelRotation;
        private Vector3 renderedPosition;
        private Quaternion renderedRotation;
        private float travelSpeed;
        private bool walkingLastFrame;

        private void Start()
        {
            grab = GetComponent<NetworkGrabbable>();
            if (!visual || !visual.clip) return;
            crawl = visual[visual.clip.name];
            if (crawl == null) return;
            modelOffset = visual.transform.localPosition;
            modelRotation = visual.transform.localRotation;
            renderedPosition = transform.position;
            renderedRotation = transform.rotation;
            crawl.wrapMode = WrapMode.Loop;
            crawl.speed = 0f;
            visual.Play(visual.clip.name);
        }

        private void LateUpdate()
        {
            if (crawl == null) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            bool walking = !grab.HasControlLease && !grab.PhysicsLocked;
            Vector3 target = transform.position;
            if (!walking || !walkingLastFrame || (target - renderedPosition).sqrMagnitude > 1.44f)
            {
                renderedPosition = target;
                renderedRotation = transform.rotation;
                travelSpeed = 0f;
            }
            else
            {
                float blend = 1f - Mathf.Exp(-followSharpness * dt);
                Vector3 previous = renderedPosition;
                renderedPosition = Vector3.Lerp(previous, target, blend);
                renderedRotation = Quaternion.Slerp(renderedRotation, transform.rotation, blend);
                float movementSpeed = Vector3.ProjectOnPlane(renderedPosition - previous, Vector3.up).magnitude / dt;
                travelSpeed = Mathf.Lerp(travelSpeed, movementSpeed, 1f - Mathf.Exp(-11f * dt));
            }
            walkingLastFrame = walking;
            visual.transform.SetPositionAndRotation(
                renderedPosition + renderedRotation * Vector3.Scale(modelOffset, transform.lossyScale),
                renderedRotation * modelRotation);

            if (!walking)
            {
                crawl.speed = 0f;
                crawl.time = 0f;
                visual.Sample();
                return;
            }
            float speed = travelSpeed > .08f ? Mathf.Clamp(travelSpeed / referenceSpeed, .15f, 2.6f) : 0f;
            crawl.speed = Mathf.MoveTowards(crawl.speed, speed, 7f * dt);
        }
    }
}
