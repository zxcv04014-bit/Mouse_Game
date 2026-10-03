using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

internal static class InspectMouseWhiskers
{
    [InitializeOnLoadMethod]
    private static void Schedule() => EditorApplication.delayCall += Inspect;
    private static int Find(int[] p, int x) { while (p[x] != x) { p[x] = p[p[x]]; x = p[x]; } return x; }
    private static void Inspect()
    {
        var renderers = Object.FindObjectsByType<SkinnedMeshRenderer>(FindObjectsSortMode.None);
        var output = new StringBuilder();
        foreach (var r in renderers)
        {
            if (!r.transform.root.name.Contains("Mouse")) continue;
            Mesh m = r.sharedMesh;
            var v = m.vertices;
            var t = m.triangles;
            int[] p = new int[v.Length];
            var welded = new Dictionary<Vector3Int, int>();
            for (int i = 0; i < v.Length; i++)
            {
                p[i] = i;
                var key = new Vector3Int(Mathf.RoundToInt(v[i].x * 10000000), Mathf.RoundToInt(v[i].y * 10000000), Mathf.RoundToInt(v[i].z * 10000000));
                if (welded.TryGetValue(key, out int prior)) p[i] = Find(p, prior); else welded[key] = i;
            }
            for (int i = 0; i < t.Length; i += 3)
            {
                int a = Find(p, t[i]);
                p[Find(p, t[i + 1])] = a;
                p[Find(p, t[i + 2])] = a;
            }
            var groups = new Dictionary<int, List<int>>();
            for (int i = 0; i < v.Length; i++)
            {
                int root = Find(p, i);
                if (!groups.TryGetValue(root, out var g)) groups[root] = g = new List<int>();
                g.Add(i);
            }
            output.AppendLine($"Renderer {r.name} mesh {m.name} path {AssetDatabase.GetAssetPath(m)} bounds {m.bounds} transform {r.transform.position} scale {r.transform.lossyScale}");
            var baked = new Mesh();
            r.BakeMesh(baked);
            var bv = baked.vertices;
            var worldBounds = new Bounds(r.transform.rotation * bv[0] + r.transform.position, Vector3.zero);
            for (int i = 0; i < bv.Length; i++) worldBounds.Encapsulate(r.transform.rotation * bv[i] + r.transform.position);
            output.AppendLine($"BAKED world bounds {worldBounds}");
            for(int i=0;i<r.bones.Length;i++) if(r.bones[i].name.Contains("spine")) output.AppendLine($"bone {r.bones[i].name} position={r.bones[i].position:F5}");
            var csv = new StringBuilder("index,x,y,z,rx,ry,rz\n");
            for(int i=0;i<bv.Length;i++)
            {
                Vector3 w=r.transform.rotation * bv[i] + r.transform.position;
                csv.AppendLine(System.FormattableString.Invariant($"{i},{w.x},{w.y},{w.z},{v[i].x},{v[i].y},{v[i].z}"));
            }
            File.WriteAllText("Library/MouseWhiskerVertices.csv",csv.ToString());
            var region = new bool[v.Length];
            for (int i=0;i<v.Length;i++) { var w=r.transform.rotation*bv[i]+r.transform.position; region[i]=Mathf.Abs(w.x)>0.25f && w.z>0.48f && w.y< -0.48f; p[i]=i; }
            for(int i=0;i<t.Length;i+=3) if(region[t[i]]&&region[t[i+1]]&&region[t[i+2]]) { int a=Find(p,t[i]);p[Find(p,t[i+1])]=a;p[Find(p,t[i+2])]=a; }
            var regions=new Dictionary<int,List<int>>();
            for(int i=0;i<v.Length;i++) if(region[i]) { int a=Find(p,i);if(!regions.TryGetValue(a,out var g))regions[a]=g=new List<int>();g.Add(i); }
            foreach(var g in regions.Values) if(g.Count>10) {var b=new Bounds(r.transform.rotation*bv[g[0]]+r.transform.position,Vector3.zero);foreach(int i in g)b.Encapsulate(r.transform.rotation*bv[i]+r.transform.position);output.AppendLine($"REGION {g[0]} count={g.Count} center={b.center:F5} size={b.size:F5}");}
            foreach (var g in groups.Values)
            {
                var b = new Bounds(v[g[0]], Vector3.zero);
                foreach (int i in g) b.Encapsulate(v[i]);
                var wb = new Bounds(r.transform.rotation * bv[g[0]] + r.transform.position, Vector3.zero);
                foreach (int i in g) wb.Encapsulate(r.transform.rotation * bv[i] + r.transform.position);
                output.AppendLine($"component first={g[0]} count={g.Count} center={b.center:F5} size={b.size:F5} posedCenter={wb.center:F5} posedSize={wb.size:F5}");
            }
            Object.DestroyImmediate(baked);
        }
        File.WriteAllText("Library/MouseWhiskerInspection.txt", output.ToString());
    }
}
