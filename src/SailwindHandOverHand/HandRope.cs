using UnityEngine;

namespace SailwindHandOverHand
{
    /// <summary>
    /// A straight length of rope from where the rope leaves the deck to the hand, drawn while the player holds it. It
    /// takes the held rope's own LineRenderer look. While the winch is clicked, stock UpdateMaterial swaps the rope's
    /// material to the shared pull material and scrolls it with the rope's length; this length uses its own copy of
    /// whichever material the rope has, with the same scroll.
    ///
    /// The rope's texture is laid along its whole path, up through the blocks to the sail, so a short length drawn with
    /// the same material and texture mode would squeeze the texture's repeats into it. For a stretched texture the copy's
    /// tiling is scaled by this length over the rope's, so the twist is as long here as on the rope beside it. A tiled
    /// texture already repeats by world length and needs no change. Any other mode, or a material with no main texture,
    /// shares the rope's material as it is.
    /// </summary>
    internal static class HandRope
    {
        private static LineRenderer _line;
        private static LineRenderer _source;
        private static readonly Vector3[] Points = new Vector3[2];
        private static Vector3[] _sourcePoints = new Vector3[16];

        // The copy of the rope's material this length draws with, and the material it was copied from.
        private static Material _copy;
        private static Material _copiedFrom;
        private static bool _logged;

        internal static void Show(RopeController rope)
        {
            _source = rope.GetComponent<LineRenderer>();
            if (_source == null)
            {
                Hide();
                return;
            }
            LineRenderer line = Ensure();
            line.gameObject.layer = _source.gameObject.layer;
            line.textureMode = _source.textureMode;
            line.alignment = _source.alignment;
            line.numCapVertices = _source.numCapVertices;
            line.numCornerVertices = _source.numCornerVertices;
            line.shadowCastingMode = _source.shadowCastingMode;
            line.receiveShadows = _source.receiveShadows;
            line.colorGradient = _source.colorGradient;
            line.widthMultiplier = _source.widthMultiplier;
            if (!_logged)
            {
                _logged = true;
                Material material = _source.sharedMaterial;
                Plugin.Log.LogInfo("Rope look: texture mode " + _source.textureMode + ", width " + _source.startWidth.ToString("0.000")
                    + ", tiling " + (material != null && material.HasProperty("_MainTex") ? material.mainTextureScale.ToString() : "none") + ".");
            }
            // Draw turns it on once it has this frame's points.
            line.enabled = false;
        }

        internal static void Draw(Vector3 from, Vector3 to)
        {
            if (_line == null) return;
            if (_source == null)
            {
                _line.enabled = false;
                return;
            }
            Points[0] = from;
            Points[1] = to;
            _line.sharedMaterial = MaterialFor(Vector3.Distance(from, to));
            // RopeEffect.DisplayRope writes ropeWidth into both ends every frame.
            _line.startWidth = _source.startWidth;
            _line.endWidth = _source.endWidth;
            _line.SetPositions(Points);
            if (!_line.enabled) _line.enabled = true;
        }

        private static Material MaterialFor(float length)
        {
            Material material = _source.sharedMaterial;
            if (material == null || _source.textureMode != LineTextureMode.Stretch || !material.HasProperty("_MainTex"))
                return material;

            // The rope's path changes as the sail swings and the rope is hauled, so its length is taken each frame.
            float sourceLength = SourceLength();
            if (sourceLength <= 0.01f || length <= 0.001f) return material;

            if (!ReferenceEquals(material, _copiedFrom) || _copy == null)
            {
                if (_copy != null) Object.Destroy(_copy);
                _copy = new Material(material) { name = material.name + " (hand)" };
                _copiedFrom = material;
            }
            // The rope's material can be changed in place (a mod recoloring ropes), so the copy follows it every frame.
            _copy.CopyPropertiesFromMaterial(material);
            Vector2 scale = material.mainTextureScale;
            _copy.mainTextureScale = new Vector2(scale.x * length / sourceLength, scale.y);
            _copy.mainTextureOffset = material.mainTextureOffset;

            return _copy;
        }

        private static float SourceLength()
        {
            int count = _source.positionCount;
            if (count < 2) return 0f;
            if (_sourcePoints.Length < count) _sourcePoints = new Vector3[Mathf.NextPowerOfTwo(count)];
            _source.GetPositions(_sourcePoints);
            Transform frame = _source.useWorldSpace ? null : _source.transform;
            float total = 0f;
            Vector3 last = frame != null ? frame.TransformPoint(_sourcePoints[0]) : _sourcePoints[0];
            for (int i = 1; i < count; i++)
            {
                Vector3 point = frame != null ? frame.TransformPoint(_sourcePoints[i]) : _sourcePoints[i];
                total += Vector3.Distance(last, point);
                last = point;
            }
            return total;
        }

        /// <summary>Not drawn this frame, keeping the rope it copies for the next Draw.</summary>
        internal static void Conceal()
        {
            if (_line != null && _line.enabled) _line.enabled = false;
        }

        internal static void Hide()
        {
            _source = null;
            if (_line != null) _line.enabled = false;
        }

        private static LineRenderer Ensure()
        {
            if (_line != null) return _line;
            var go = new GameObject("HandOverHandRope");
            // Under the runner, which is kept across scene loads.
            if (Runner.Root != null) go.transform.SetParent(Runner.Root, false);
            else Object.DontDestroyOnLoad(go);
            _line = go.AddComponent<LineRenderer>();
            _line.useWorldSpace = true;
            _line.loop = false;
            _line.positionCount = 2;
            _line.enabled = false;
            return _line;
        }
    }
}
