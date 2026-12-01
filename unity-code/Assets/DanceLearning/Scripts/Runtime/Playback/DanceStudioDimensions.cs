using UnityEngine;

namespace DanceLearning
{
    /// <summary>スタジオの寸法調整用Inspectorと、市松模様の実寸表示を支えるコンポーネント。</summary>
    [DisallowMultipleComponent]
    [ExecuteAlways]
    public sealed class DanceStudioDimensions : MonoBehaviour
    {
        private static readonly int BaseMapTransform = Shader.PropertyToID("_BaseMap_ST");

        [SerializeField, HideInInspector] private MeshRenderer floorRenderer;
        [SerializeField, HideInInspector] private Material checkerFloorMaterial;

        private bool hasFloorOverride;
        private Vector4 lastFloorTransform;

        /// <summary>スタジオ作成時に床と市松模様用の共用マテリアルを登録する。</summary>
        public void ConfigureFloor(MeshRenderer renderer, Material checkerMaterial)
        {
            floorRenderer = renderer;
            checkerFloorMaterial = checkerMaterial;
            RefreshFloorPattern();
        }

        /// <summary>保存した寸法に合わせ、床の中央を境界として50 cmのマスを並べる。</summary>
        public void RefreshFloorPattern()
        {
            if (floorRenderer == null)
                return;

            var material = floorRenderer.sharedMaterial;
            if (isActiveAndEnabled && material != null && material == checkerFloorMaterial)
            {
                var floor = floorRenderer.transform;
                var width = floor.TransformVector(Vector3.right).magnitude;
                var depth = floor.TransformVector(Vector3.forward).magnitude;
                var mapTransform = new Vector4(width, depth, -0.5f * width, -0.5f * depth);
                var scale = material.GetTextureScale("_BaseMap");
                var offset = material.GetTextureOffset("_BaseMap");
                var materialTransform = new Vector4(scale.x, scale.y, offset.x, offset.y);
                // 共用マテリアルと寸法が異なる床だけ、Renderer単位でUVの繰り返しを上書きする。
                if (mapTransform != materialTransform)
                {
                    if (!hasFloorOverride || lastFloorTransform != mapTransform)
                    {
                        var properties = new MaterialPropertyBlock();
                        properties.SetVector(BaseMapTransform, mapTransform);
                        floorRenderer.SetPropertyBlock(properties);
                        hasFloorOverride = true;
                        lastFloorTransform = mapTransform;
                    }
                    return;
                }
            }

            // 木目床や既定寸法に戻ったら、マテリアル側の設定を使う。
            if (hasFloorOverride)
            {
                floorRenderer.SetPropertyBlock(null);
                hasFloorOverride = false;
            }
        }

        /// <summary>シーンやPrefabを開いたときに、保存済みの床寸法から表示設定を復元する。</summary>
        private void OnEnable() => RefreshFloorPattern();

        /// <summary>コンポーネントの無効化時は、床に設定したUVの上書きを取り除く。</summary>
        private void OnDisable() => RefreshFloorPattern();

#if UNITY_EDITOR
        /// <summary>編集時のUndoやPrefabオーバーライドの復元後も、床の表示を形状に合わせる。</summary>
        private void Update()
        {
            if (!Application.IsPlaying(gameObject))
                RefreshFloorPattern();
        }
#endif
    }
}
