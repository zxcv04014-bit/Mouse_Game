using System.Linq;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The tunnel mouth a scene starts from: a hole torn in the floor at this object's position (built at runtime, no
/// colliders, so mice walk over it). When the local mouse arrives at its spawn point near the hole, it is put under the
/// floor and climbs out, hopping onto its spawn spot facing this object's forward. Used in CerberusApproach, where the
/// party comes out of the burrow Medusa dived into.
/// </summary>
public sealed class MouseBurrowArrival : MonoBehaviour
{
    [SerializeField, Min(.4f)] private float holeRadius = 1.05f;
    [SerializeField, Tooltip("Spawn points farther than this from the hole are left alone (no climb-out).")]
    private float claimRadius = 4.5f;
    [SerializeField, Tooltip("Landing spots are kept at least this far from the hole's edge.")]
    private float landingClearance = 1.1f;
    [SerializeField] private AudioClip[] emergeSounds = new AudioClip[0];
    [SerializeField, Range(0f, 1f)] private float emergeVolume = .75f;

    private float floorY;
    private bool built, done;
    private float sceneStart;
    private MouseNetworkSpawnPoint[] spawns;

    private void Start()
    {
        sceneStart = Time.unscaledTime;
        floorY = MeasureFloor();
        Build();
    }

    private void Update()
    {
        if (done) return;
        var nm = NetworkManager.Singleton;
        if (!nm || !nm.IsListening || !nm.IsClient) { if (Time.unscaledTime - sceneStart > 20f) done = true; return; }
        var local = nm.LocalClient?.PlayerObject;
        if (!local) return;
        // Wait for the spawn teleport: the mouse is placed on a spawn point near the hole.
        Vector3 at = local.transform.position;
        Vector3 flat = at - transform.position; flat.y = 0f;
        if (flat.magnitude > claimRadius || Mathf.Abs(at.y - floorY) > 2f || !OnSpawnPoint(at))
        {
            if (Time.unscaledTime - sceneStart > 20f) done = true; // spawned elsewhere (debug warp): skip
            return;
        }
        done = true;
        Vector3 center = new Vector3(transform.position.x, floorY, transform.position.z);
        float keep = holeRadius + landingClearance;
        Vector3 landing = at;
        if (flat.magnitude < keep)
            landing = center + (flat.sqrMagnitude > .01f ? flat.normalized : transform.forward) * keep;
        landing.y = floorY;
        // Mice climb out one after another (by client id), so they don't overlap in the hole.
        float delay = .15f + .45f * IndexOf(nm, nm.LocalClientId);
        var sound = emergeSounds != null && emergeSounds.Length > 0 ? emergeSounds[Random.Range(0, emergeSounds.Length)] : null;
        MouseBurrowTravel.For(local.gameObject).BeginEmerge(center, landing, transform.forward, delay, sound, emergeVolume);
    }

    // Right where the spawn teleport put it (not just passing by, or still falling from the previous scene).
    private bool OnSpawnPoint(Vector3 at)
    {
        if (spawns == null) spawns = FindObjectsByType<MouseNetworkSpawnPoint>(FindObjectsSortMode.None);
        foreach (var s in spawns) if (s && (s.transform.position - at).sqrMagnitude < .6f * .6f) return true;
        return false;
    }

    private static int IndexOf(NetworkManager nm, ulong id)
    {
        var ids = nm.ConnectedClientsIds != null && nm.ConnectedClientsIds.Count > 0 ? nm.ConnectedClientsIds.OrderBy(x => x).ToList() : null;
        int i = ids != null ? ids.IndexOf(id) : -1;
        return i < 0 ? (int)(id % 3) : i;
    }

    private float MeasureFloor()
    {
        float best = float.NegativeInfinity;
        for (int i = 0; i < 8; i++)
        {
            float a = i / 8f * Mathf.PI * 2f;
            Vector3 at = transform.position + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (holeRadius + .9f) + Vector3.up * 2f;
            if (Physics.Raycast(at, Vector3.down, out var hit, 5f, ~0, QueryTriggerInteraction.Ignore)
                && !hit.collider.GetComponentInParent<NetworkMousePlayer>())
                best = Mathf.Max(best, hit.point.y);
        }
        return float.IsInfinity(best) ? transform.position.y : best;
    }

    // A black pit with a ragged rim of packed earth and broken floor stones (same look as Medusa's burrow).
    private void Build()
    {
        if (built) return;
        built = true;
        var root = new GameObject("Tunnel Mouth (runtime)").transform;
        root.SetParent(transform, false);
        root.position = new Vector3(transform.position.x, floorY, transform.position.z);
        var lit = Shader.Find("Universal Render Pipeline/Lit");
        var unlit = Shader.Find("Universal Render Pipeline/Unlit");
        var dark = new Material(unlit ? unlit : lit) { name = "Tunnel Dark" };
        dark.SetColor("_BaseColor", new Color(.01f, .008f, .006f));
        var earth = new Material(lit) { name = "Tunnel Earth" };
        earth.SetColor("_BaseColor", new Color(.21f, .15f, .1f));
        earth.SetFloat("_Smoothness", .05f);
        var stone = new Material(lit) { name = "Tunnel Floor Stone" };
        stone.SetColor("_BaseColor", new Color(.36f, .34f, .31f));
        stone.SetFloat("_Smoothness", .1f);
        AddDisc(root, "Tunnel Earth Ring", holeRadius + .55f, .02f, earth);
        AddDisc(root, "Tunnel Hole", holeRadius, .04f, dark);
        AddDisc(root, "Tunnel Throat", holeRadius * .7f, .06f, dark);
        var random = new System.Random(23);
        for (int i = 0; i < 18; i++)
        {
            float a = i / 18f * Mathf.PI * 2f + (float)random.NextDouble() * .3f;
            bool slab = i % 3 == 0;
            var lump = GameObject.CreatePrimitive(slab ? PrimitiveType.Cube : PrimitiveType.Sphere);
            Destroy(lump.GetComponent<Collider>());
            lump.name = slab ? "Tunnel Broken Tile" : "Tunnel Rim";
            lump.transform.SetParent(root, false);
            float r = holeRadius + .12f + .3f * (float)random.NextDouble();
            lump.transform.localPosition = new Vector3(Mathf.Cos(a) * r, slab ? .06f : .04f, Mathf.Sin(a) * r);
            lump.transform.localRotation = Quaternion.Euler(slab ? 12f : 0f, (float)random.NextDouble() * 360f, (float)random.NextDouble() * 20f);
            float size = .35f + .3f * (float)random.NextDouble();
            lump.transform.localScale = slab ? new Vector3(size * 1.3f, .12f, size) : new Vector3(size * 1.4f, size * .4f, size);
            var renderer = lump.GetComponent<Renderer>();
            renderer.sharedMaterial = slab ? stone : earth;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        }
    }

    private static void AddDisc(Transform parent, string name, float radius, float y, Material material)
    {
        const int segments = 28;
        var vertices = new Vector3[segments + 1];
        var triangles = new int[segments * 3];
        for (int i = 0; i < segments; i++)
        {
            float a = i / (float)segments * Mathf.PI * 2f;
            float r = radius * (1f + .07f * Mathf.Sin(i * 2.7f) + .04f * Mathf.Sin(i * 5.3f));
            vertices[i + 1] = new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
            triangles[i * 3] = 0; triangles[i * 3 + 1] = i + 2 > segments ? 1 : i + 2; triangles[i * 3 + 2] = i + 1;
        }
        var mesh = new Mesh { name = name, vertices = vertices, triangles = triangles };
        mesh.RecalculateNormals(); mesh.RecalculateBounds();
        var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        go.transform.SetParent(parent, false);
        go.transform.localPosition = new Vector3(0f, y, 0f);
        go.GetComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = go.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }

    private void OnDrawGizmos()
    {
        Gizmos.color = new Color(.35f, .22f, .1f, .8f);
        Gizmos.DrawWireSphere(transform.position, holeRadius);
        Gizmos.DrawRay(transform.position + Vector3.up * .1f, transform.forward * 2f);
    }
}
