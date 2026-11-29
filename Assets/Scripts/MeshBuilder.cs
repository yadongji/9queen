using System.Collections.Generic;
using UnityEngine;

namespace Emberwatch
{
    /// <summary>
    /// 把若干低多边形基元烘焙进一个带顶点色的网格。
    /// 兵团士兵数量多，必须避免"每个零件一个 GameObject"，否则几百人就会掉帧。
    /// </summary>
    internal sealed class MeshBuilder
    {
        private readonly List<Vector3> vertices = new List<Vector3>();
        private readonly List<Vector3> normals = new List<Vector3>();
        private readonly List<Color> colors = new List<Color>();
        private readonly List<int> triangles = new List<int>();

        public void AddBox(Vector3 center, Vector3 size, Color color, Quaternion? rotation = null)
        {
            AddPrism(center, size, color, 4, 1f, rotation);
        }

        public void AddPrism(Vector3 center, Vector3 size, Color color, int sides, float tipScale,
            Quaternion? rotation = null)
        {
            float radius = sides == 4 ? 0.7071068f : 0.5f;
            float offset = sides == 4 ? Mathf.PI * 0.25f : 0f;
            Quaternion rot = rotation ?? Quaternion.identity;

            for (int side = 0; side < sides; side++)
            {
                float a1 = offset + Mathf.PI * 2f * side / sides;
                float a2 = offset + Mathf.PI * 2f * (side + 1) / sides;
                Vector3 bottom1 = new Vector3(Mathf.Cos(a1) * radius, -0.5f, Mathf.Sin(a1) * radius);
                Vector3 bottom2 = new Vector3(Mathf.Cos(a2) * radius, -0.5f, Mathf.Sin(a2) * radius);
                Vector3 top1 = new Vector3(bottom1.x * tipScale, 0.5f, bottom1.z * tipScale);
                Vector3 top2 = new Vector3(bottom2.x * tipScale, 0.5f, bottom2.z * tipScale);

                // 侧面
                AddQuad(bottom1, top1, top2, bottom2, color, rot, center, size);
                if (tipScale < 0.999f)
                {
                    // 锥顶扇面
                    AddTriangle(new Vector3(0f, 0.5f, 0f), top2, top1, color, rot, center, size);
                }
                // 底面
                AddTriangle(new Vector3(0f, -0.5f, 0f), bottom1, bottom2, color, rot, center, size);
            }
        }

        /// <summary>六面宝石/晶体，用于头部与发光核心。</summary>
        public void AddGem(Vector3 center, Vector3 size, Color color, Quaternion? rotation = null)
        {
            Quaternion rot = rotation ?? Quaternion.identity;
            for (int side = 0; side < 6; side++)
            {
                float a1 = Mathf.PI * side / 3f;
                float a2 = Mathf.PI * (side + 1) / 3f;
                Vector3 p1 = new Vector3(Mathf.Cos(a1) * 0.5f, 0f, Mathf.Sin(a1) * 0.5f);
                Vector3 p2 = new Vector3(Mathf.Cos(a2) * 0.5f, 0f, Mathf.Sin(a2) * 0.5f);
                AddTriangle(new Vector3(0f, 0.5f, 0f), p2, p1, color, rot, center, size);
                AddTriangle(new Vector3(0f, -0.5f, 0f), p1, p2, color, rot, center, size);
            }
        }

        /// <summary>沿 from→to 的细长杆，用于长矛、法杖、弓臂。</summary>
        public void AddRod(Vector3 from, Vector3 to, float width, Color color)
        {
            Vector3 direction = to - from;
            if (direction.sqrMagnitude < 0.000001f)
                return;
            Quaternion rotation = Quaternion.FromToRotation(Vector3.up, direction.normalized);
            AddBox((from + to) * 0.5f, new Vector3(width, direction.magnitude, width), color, rotation);
        }

        private void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color, Quaternion rot, Vector3 center,
            Vector3 size)
        {
            AddTriangle(a, b, c, color, rot, center, size);
            AddTriangle(a, c, d, color, rot, center, size);
        }

        private void AddTriangle(Vector3 a, Vector3 b, Vector3 c, Color color, Quaternion rot, Vector3 center,
            Vector3 size)
        {
            Vector3 wa = Transform(a, rot, center, size);
            Vector3 wb = Transform(b, rot, center, size);
            Vector3 wc = Transform(c, rot, center, size);
            Vector3 normal = Vector3.Cross(wb - wa, wc - wa).normalized;

            int baseIndex = vertices.Count;
            vertices.Add(wa); vertices.Add(wb); vertices.Add(wc);
            normals.Add(normal); normals.Add(normal); normals.Add(normal);
            colors.Add(color); colors.Add(color); colors.Add(color);
            triangles.Add(baseIndex); triangles.Add(baseIndex + 1); triangles.Add(baseIndex + 2);
        }

        private static Vector3 Transform(Vector3 point, Quaternion rotation, Vector3 center, Vector3 size)
        {
            return center + rotation * new Vector3(point.x * size.x, point.y * size.y, point.z * size.z);
        }

        public Mesh Build(string name)
        {
            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
