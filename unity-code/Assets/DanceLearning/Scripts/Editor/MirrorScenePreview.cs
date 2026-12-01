using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace DanceLearning.Editor
{
    /// <summary>編集時の鏡枠とアバターの鏡像をSceneビューのカメラに描画する。</summary>
    [InitializeOnLoad]
    internal static class MirrorScenePreview
    {
        private static readonly Dictionary<SkinnedMeshRenderer, Mesh> BakedMeshes = new();
        private static readonly List<Material> Materials = new();
        private static readonly MaterialPropertyBlock Properties = new();
        private static Mesh markerMesh;

        /// <summary>描画と、編集時だけ使う一時メッシュの解放を登録する。</summary>
        static MirrorScenePreview()
        {
            RenderPipelineManager.beginCameraRendering += DrawPreview;
            EditorSceneManager.sceneClosed += _ => ReleaseMeshes();
            EditorApplication.playModeStateChanged += _ => ReleaseMeshes();
            AssemblyReloadEvents.beforeAssemblyReload += ReleaseMeshes;
            EditorApplication.quitting += ReleaseMeshes;
        }

        /// <summary>カリング前に、表示中のステージの鏡枠と鏡像をSceneビューへ提出する。</summary>
        private static void DrawPreview(ScriptableRenderContext context, Camera camera)
        {
            // 再生に入ると既存の鏡が描画されるので、編集時のSceneビューだけを対象にする。
            if (camera.cameraType != CameraType.SceneView || EditorApplication.isPlayingOrWillChangePlaymode)
                return;

            var stage = StageUtility.GetCurrentStageHandle();
            var visibility = SceneVisibilityManager.instance;
            foreach (var playback in Object.FindObjectsByType<DancePlayback>(FindObjectsSortMode.None))
            {
                if (!stage.Contains(playback.gameObject) || visibility.IsHidden(playback.gameObject) ||
                    !playback.TryGetMirrorPreview(out var reflection, out var frame))
                    continue;

                if (markerMesh == null)
                    markerMesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
                foreach (var (matrix, material, properties) in frame)
                    DrawMesh(camera, markerMesh, matrix, material, 0, 0, properties);

                // 編集中の姿勢と材質を取得し、収録設定にある全アバターを鏡面の奥行き方向に反転する。
                foreach (var avatar in playback.GetMirrorPreviewAvatars())
                {
                    if (!stage.Contains(avatar))
                        continue;

                    foreach (var renderer in avatar.GetComponentsInChildren<Renderer>())
                    {
                        if (renderer.enabled && !renderer.forceRenderingOff && !visibility.IsHidden(renderer.gameObject))
                            DrawReflection(camera, renderer, reflection);
                    }
                }
            }
        }

        /// <summary>通常のメッシュとスキン付きメッシュを現在の姿勢で反射し、サブメッシュごとに描画する。</summary>
        private static void DrawReflection(Camera camera, Renderer renderer, Matrix4x4 reflection)
        {
            Mesh mesh;
            if (renderer is SkinnedMeshRenderer skinned && skinned.sharedMesh != null)
            {
                if (!BakedMeshes.TryGetValue(skinned, out mesh))
                {
                    mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
                    BakedMeshes.Add(skinned, mesh);
                }
                // スケールは描画時の行列に含まれるため、姿勢のベイクには含めない。
                skinned.BakeMesh(mesh, false);
            }
            else if (renderer is MeshRenderer && renderer.TryGetComponent<MeshFilter>(out var filter))
            {
                mesh = filter.sharedMesh;
            }
            else
            {
                return;
            }

            if (mesh == null || mesh.subMeshCount == 0)
                return;

            var matrix = reflection * renderer.localToWorldMatrix;
            renderer.GetSharedMaterials(Materials);
            for (var index = 0; index < Materials.Count; index++)
            {
                renderer.GetPropertyBlock(Properties, index);
                if (Properties.isEmpty)
                    renderer.GetPropertyBlock(Properties);

                // メッシュより材質が多い場合、Rendererと同じく最後のサブメッシュに重ねる。
                DrawMesh(camera, mesh, matrix, Materials[index], renderer.gameObject.layer,
                    Mathf.Min(index, mesh.subMeshCount - 1), Properties);
            }
        }

        /// <summary>確認用メッシュは指定カメラだけに表示し、シーンにオブジェクトを生成しない。</summary>
        private static void DrawMesh(Camera camera, Mesh mesh, Matrix4x4 matrix, Material material, int layer,
            int submesh, MaterialPropertyBlock properties)
        {
            if (mesh != null && material != null)
            {
                Graphics.DrawMesh(mesh, matrix, material, layer, camera, submesh, properties,
                    ShadowCastingMode.Off, true, null, LightProbeUsage.Off);
            }
        }

        /// <summary>スキン付き鏡像の描画に再利用した一時メッシュをすべて破棄する。</summary>
        private static void ReleaseMeshes()
        {
            foreach (var mesh in BakedMeshes.Values)
                Object.DestroyImmediate(mesh);
            BakedMeshes.Clear();
        }
    }
}
