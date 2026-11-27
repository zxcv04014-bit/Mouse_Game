using UnityEngine;

namespace ForestTemple
{
    // Client-only visual: a stone guardian armour plate that was just broken off.
    // The plate (a baked copy of the piece) pops off the body, tumbles and falls, then crumbles away,
    // with a few rock chips spraying out. No colliders, no networking; it cleans itself up.
    public sealed class ForestArmorDebris : MonoBehaviour
    {
        private Vector3 velocity, spin;
        private float age, life, floorY;
        private Vector3 startScale;
        private Mesh ownedMesh;

        /// <summary>Breaks <paramref name="piece"/> off its guardian: hides nothing itself, only spawns the debris.</summary>
        public static void Spawn(GameObject piece, Transform guardian, float size)
        {
            var renderer = piece ? piece.GetComponent<Renderer>() : null;
            if (!renderer) return;
            Mesh mesh; bool owned = false;
            if (renderer is SkinnedMeshRenderer skinned)
            {
                mesh = new Mesh { name = piece.name + " (broken)" };
                skinned.BakeMesh(mesh, true);
                owned = true;
            }
            else
            {
                var filter = piece.GetComponent<MeshFilter>();
                if (!filter || !filter.sharedMesh) return;
                mesh = filter.sharedMesh;
            }
            Vector3 center = renderer.bounds.center;
            Vector3 outward = center - guardian.position; outward.y = 0f;
            outward = outward.sqrMagnitude > 1e-4f ? outward.normalized : guardian.forward;
            float floor = guardian.position.y;

            var plate = new GameObject(piece.name + " (broken)");
            plate.transform.SetPositionAndRotation(piece.transform.position, piece.transform.rotation);
            plate.transform.localScale = owned ? Vector3.one : piece.transform.lossyScale;
            plate.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = plate.AddComponent<MeshRenderer>();
            r.sharedMaterials = renderer.sharedMaterials;
            var d = plate.AddComponent<ForestArmorDebris>();
            d.ownedMesh = owned ? mesh : null;
            d.Launch(outward * 2.2f * size + Vector3.up * 2.6f * size, Random.onUnitSphere * 220f, 1.6f, floor, center);

            // Rock chips from the same material.
            for (int i = 0; i < 9; i++)
            {
                var chip = GameObject.CreatePrimitive(i % 2 == 0 ? PrimitiveType.Cube : PrimitiveType.Sphere);
                Destroy(chip.GetComponent<Collider>());
                chip.name = "Armor Chip";
                chip.transform.position = center + Random.insideUnitSphere * .2f * size;
                chip.transform.rotation = Random.rotation;
                chip.transform.localScale = Vector3.one * Random.Range(.05f, .13f) * size;
                chip.GetComponent<Renderer>().sharedMaterial = renderer.sharedMaterial;
                Vector3 dir = (outward + Random.insideUnitSphere * .9f + Vector3.up * .6f).normalized;
                chip.AddComponent<ForestArmorDebris>().Launch(dir * Random.Range(2.5f, 4.5f) * size, Random.onUnitSphere * 540f, Random.Range(.7f, 1.1f), floor, chip.transform.position);
            }
        }

        private void Launch(Vector3 v, Vector3 angular, float lifetime, float floor, Vector3 pivot)
        {
            velocity = v; spin = angular; life = lifetime; floorY = floor;
            startScale = transform.localScale;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            age += dt;
            velocity += Physics.gravity * dt;
            transform.position += velocity * dt;
            transform.rotation = Quaternion.Euler(spin * dt) * transform.rotation;
            // Bounce once off the plaza floor, losing most energy.
            if (transform.position.y < floorY + .05f && velocity.y < 0f)
            {
                var p = transform.position; p.y = floorY + .05f; transform.position = p;
                velocity = new Vector3(velocity.x * .4f, -velocity.y * .25f, velocity.z * .4f);
                spin *= .4f;
            }
            // Crumble away over the last 40 % of its life.
            float t = Mathf.InverseLerp(life * .6f, life, age);
            transform.localScale = startScale * (1f - t * t);
            if (age >= life) Destroy(gameObject);
        }

        private void OnDestroy()
        {
            if (ownedMesh) Destroy(ownedMesh);
        }
    }
}
