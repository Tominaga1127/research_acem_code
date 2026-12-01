using System;
using UnityEditor;
using UnityEngine;

namespace DanceLearning.Editor
{
    /// <summary>スタジオの壁の内寸をInspectorに表示し、形状の寸法変更を保存する。</summary>
    [CustomEditor(typeof(DanceStudioDimensions))]
    public sealed class DanceStudioDimensionsEditor : UnityEditor.Editor
    {
        private const float MinimumDimension = 1f;
        private const string UndoLabel = "Resize Dance Studio";

        /// <summary>入力が確定したとき、編集中のスタジオの幅と奥行きを更新する。</summary>
        public override void OnInspectorGUI()
        {
            var studio = (DanceStudioDimensions)target;
            if (!TryGetDimensions(studio, out var dimensions))
            {
                EditorGUILayout.HelpBox("スタジオの床・天井・壁を確認してください。", MessageType.Warning);
                return;
            }

            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode ||
                       EditorUtility.IsPersistent(studio)))
            {
                EditorGUI.BeginChangeCheck();
                var width = EditorGUILayout.DelayedFloatField("Width (m)", dimensions.x);
                var depth = EditorGUILayout.DelayedFloatField("Depth (m)", dimensions.y);
                if (EditorGUI.EndChangeCheck())
                    Resize(studio, new Vector2(width, depth));
            }

            if (EditorUtility.IsPersistent(studio))
                EditorGUILayout.HelpBox("Prefabを開くと寸法を編集できます。", MessageType.Info);
        }

        /// <summary>左右と前後の壁の内面間を、ルートのスケールを含むメートル単位で返す。</summary>
        public static bool TryGetDimensions(DanceStudioDimensions studio, out Vector2 dimensions)
        {
            dimensions = default;
            var root = studio.transform;
            if (root.Find("Floor") == null || root.Find("Ceiling") == null ||
                !TryGetWallEdge(root, "Left Wall", Vector3.right, out var left) ||
                !TryGetWallEdge(root, "Right Wall", Vector3.left, out var right) ||
                !TryGetWallEdge(root, "Back Wall", Vector3.forward, out var back) ||
                !TryGetWallEdge(root, "Front Wall", Vector3.back, out var front))
                return false;

            var unitScale = GetUnitScale(root);
            dimensions = Vector2.Scale(new Vector2(right.x - left.x, front.z - back.z), unitScale);
            return dimensions.x > 0f && dimensions.y > 0f;
        }

        /// <summary>中心を基準に各部材を広げる。すべてのTransformを一度のUndoで戻せるよう記録する。</summary>
        public static void Resize(DanceStudioDimensions studio, Vector2 requested)
        {
            if (!TryGetDimensions(studio, out var current))
                return;

            var target = new Vector2(ValidateDimension(requested.x, current.x), ValidateDimension(requested.y, current.y));
            if (target == current)
                return;

            var root = studio.transform;
            var floor = root.Find("Floor");
            var walls = root.Find("Walls");
            var unitScale = GetUnitScale(root);
            var change = (target - current) / unitScale;
            var ratio = target / current;

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(UndoLabel);
            ResizeSlab(floor, change);
            ResizeSlab(root.Find("Ceiling"), change);
            // 壁に沿う方向に部材を伸縮し、垂直方向には厚みを維持したまま壁と一緒に移動する。
            foreach (Transform part in walls)
            {
                var position = part.localPosition;
                var scale = part.localScale;
                switch (part.name)
                {
                    case "Left Wall":
                    case "Right Wall":
                        position.x += Mathf.Sign(position.x) * change.x * 0.5f;
                        scale.z += change.y;
                        break;
                    case "Front Wall":
                    case "Back Wall":
                        position.z += Mathf.Sign(position.z) * change.y * 0.5f;
                        scale.x += change.x;
                        break;
                    default:
                        // 腰壁などは壁に沿う位置と長さを同じ比率で調整し、継ぎ目を均等に保つ。
                        if (part.name.StartsWith("Side ", StringComparison.Ordinal))
                        {
                            position.x += Mathf.Sign(position.x) * change.x * 0.5f;
                            position.z *= ratio.y;
                            scale.z *= ratio.y;
                        }
                        else if (part.name.StartsWith("End ", StringComparison.Ordinal))
                        {
                            position.z += Mathf.Sign(position.z) * change.y * 0.5f;
                            position.x *= ratio.x;
                            scale.x *= ratio.x;
                        }
                        else
                        {
                            continue;
                        }
                        break;
                }
                ApplyTransform(part, position, scale);
            }

            studio.RefreshFloorPattern();
            SceneView.RepaintAll();
        }

        /// <summary>壁のBoxColliderからスタジオ座標系で内面の位置を求める。</summary>
        private static bool TryGetWallEdge(Transform root, string wallName, Vector3 inward, out Vector3 edge)
        {
            edge = default;
            var wall = root.Find("Walls/" + wallName);
            if (wall == null || !wall.TryGetComponent<BoxCollider>(out var collider))
                return false;

            var wallEdge = collider.center + Vector3.Scale(collider.size * 0.5f, inward);
            edge = root.InverseTransformPoint(wall.TransformPoint(wallEdge));
            return true;
        }

        /// <summary>スタジオのローカル座標1単位が各水平軸で何メートルかを返す。</summary>
        private static Vector2 GetUnitScale(Transform root) =>
            new Vector2(root.TransformVector(Vector3.right).magnitude, root.TransformVector(Vector3.forward).magnitude);

        /// <summary>数値が有限なら下限まで補正し、有限でなければ直前の内寸を使う。</summary>
        private static float ValidateDimension(float requested, float current) =>
            float.IsFinite(requested) ? Mathf.Max(MinimumDimension, requested) : current;

        /// <summary>床と天井の中心・厚みを保ったまま幅と奥行きを変更する。</summary>
        private static void ResizeSlab(Transform slab, Vector2 change)
        {
            var scale = slab.localScale + new Vector3(change.x, 0f, change.y);
            ApplyTransform(slab, slab.localPosition, scale);
        }

        /// <summary>形状に変更がある部材をUndoに登録し、Prefabインスタンスの場合はオーバーライドを記録する。</summary>
        private static void ApplyTransform(Transform part, Vector3 position, Vector3 scale)
        {
            if (part.localPosition == position && part.localScale == scale)
                return;

            Undo.RecordObject(part, UndoLabel);
            part.localPosition = position;
            part.localScale = scale;
            PrefabUtility.RecordPrefabInstancePropertyModifications(part);
        }
    }
}
