using UnityEngine;
using UnityEngine.Rendering;

namespace Emberwatch
{
    /// <summary>
    /// 建造区域的贴地高亮。
    /// 每个格位铺一块贴地的四边形：可放置为绿色带亮边与细网格，
    /// 不可放置为红色带流动斜纹。参考即时战略的放置预览，但完全由程序生成。
    /// </summary>
    public sealed class PlacementOverlay : System.IDisposable
    {
        public enum State
        {
            Valid,
            Hover,
            Invalid
        }

        private readonly Mesh quad;
        private readonly Material valid;
        private readonly Material hover;
        private readonly Material invalid;

        public PlacementOverlay()
        {
            quad = BuildQuad();
            Shader shader = Resources.Load<Shader>("Placement");
            if (shader == null)
                shader = Shader.Find("Sprites/Default");

            valid = NewMaterial(shader, "Placement valid", new Color(0.36f, 1.0f, 0.55f), 0.30f, 1.35f, 0f, 0.30f);
            hover = NewMaterial(shader, "Placement hover", new Color(0.55f, 1.0f, 0.68f), 0.42f, 2.10f, 0f, 0.45f);
            invalid = NewMaterial(shader, "Placement invalid", new Color(1.0f, 0.32f, 0.26f), 0.24f, 1.10f, 1f, 0.10f);
        }

        private static Material NewMaterial(Shader shader, string name, Color tint, float fill, float edge,
            float stripe, float grid)
        {
            var material = new Material(shader)
            {
                name = name,
                renderQueue = 3000
            };
            material.SetColor("_Color", tint);
            material.SetFloat("_Fill", fill);
            material.SetFloat("_Edge", edge);
            material.SetFloat("_Stripe", stripe);
            material.SetFloat("_Grid", grid);
            return material;
        }

        private static Mesh BuildQuad()
        {
            var mesh = new Mesh { name = "Placement quad" };
            mesh.SetVertices(new[]
            {
                new Vector3(-0.5f, 0f, -0.5f),
                new Vector3(-0.5f, 0f, 0.5f),
                new Vector3(0.5f, 0f, 0.5f),
                new Vector3(0.5f, 0f, -0.5f)
            });
            mesh.SetUVs(0, new[]
            {
                new Vector2(0f, 0f),
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
                new Vector2(1f, 0f)
            });
            mesh.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>每帧调用一次，让高亮有呼吸感。</summary>
        public void Animate()
        {
            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 4.2f);
            valid.SetFloat("_Pulse", pulse * 0.22f);
            hover.SetFloat("_Pulse", pulse * 0.30f);
            invalid.SetFloat("_Pulse", pulse * 0.10f);
        }

        public void Draw(Vector3 center, float width, float depth, State state)
        {
            Material material = state == State.Hover ? hover : state == State.Invalid ? invalid : valid;
            var renderParams = new RenderParams(material)
            {
                worldBounds = new Bounds(center, new Vector3(6f, 2f, 6f)),
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false
            };
            Matrix4x4 matrix = Matrix4x4.TRS(center + Vector3.up * 0.028f, Quaternion.identity,
                new Vector3(width, 1f, depth));
            Graphics.RenderMesh(renderParams, quad, 0, matrix);
        }

        public void Dispose()
        {
            if (quad != null)
                Object.Destroy(quad);
            if (valid != null)
                Object.Destroy(valid);
            if (hover != null)
                Object.Destroy(hover);
            if (invalid != null)
                Object.Destroy(invalid);
        }
    }
}
