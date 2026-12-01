using System.Linq;
using DanceLearning.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DanceLearning.Tests
{
    /// <summary>Inspectorの寸法変更、保存、Undoと編集時の鏡面を検証する。</summary>
    public sealed class DanceStudioDimensionsTests
    {
        private const string MainPath = "Assets/DanceLearning/Scenes/Main.unity";
        private const string PrefabPath = "Assets/DanceLearning/Prefabs/Presentation/DanceStudio.prefab";

        /// <summary>検証中の寸法変更を破棄し、作業用シーンを元の状態に戻す。</summary>
        [TearDown]
        public void ReloadMain() => EditorSceneManager.OpenScene(MainPath);

        /// <summary>幅と奥行きを順に変え、床・天井・壁・装飾が接続した状態を保つことを確認する。</summary>
        [Test]
        public void ResizingEachAxisKeepsRoomEnclosed()
        {
            var studio = OpenStudio();
            var root = studio.transform;
            var initialPosition = root.position;
            AssertDimensions(studio, 12f, 16f);
            var inspector = UnityEditor.Editor.CreateEditor(studio);
            var inspectorType = inspector.GetType();
            Object.DestroyImmediate(inspector);
            Assert.That(inspectorType, Is.EqualTo(typeof(DanceStudioDimensionsEditor)));

            DanceStudioDimensionsEditor.Resize(studio, new Vector2(10f, 16f));
            AssertDimensions(studio, 10f, 16f);
            DanceStudioDimensionsEditor.Resize(studio, new Vector2(10f, 18f));
            AssertDimensions(studio, 10f, 18f);
            Physics.SyncTransforms();

            var floor = root.Find("Floor").GetComponent<BoxCollider>().bounds;
            var ceiling = root.Find("Ceiling").GetComponent<BoxCollider>().bounds;
            var walls = root.Find("Walls");
            var front = walls.Find("Front Wall").GetComponent<BoxCollider>().bounds;
            var right = walls.Find("Right Wall").GetComponent<BoxCollider>().bounds;
            Assert.That(root.position, Is.EqualTo(initialPosition));
            Assert.That(floor.size.x, Is.EqualTo(10.4f).Within(0.001f));
            Assert.That(floor.size.z, Is.EqualTo(18.4f).Within(0.001f));
            Assert.That(ceiling.size.x, Is.EqualTo(floor.size.x).Within(0.001f));
            Assert.That(ceiling.size.z, Is.EqualTo(floor.size.z).Within(0.001f));
            Assert.That(ceiling.min.y - floor.max.y, Is.EqualTo(4f).Within(0.001f));
            Assert.That(front.size.z, Is.EqualTo(0.2f).Within(0.001f));
            Assert.That(right.size.x, Is.EqualTo(0.2f).Within(0.001f));
            Assert.That(front.max.z, Is.EqualTo(floor.max.z).Within(0.001f));
            Assert.That(front.max.x, Is.EqualTo(right.max.x).Within(0.001f));
            Assert.That(front.min.z, Is.EqualTo(right.max.z).Within(0.001f));
            Assert.That(walls.Find("Side Skirting 1").localScale.z, Is.EqualTo(18f).Within(0.001f));
            Assert.That(walls.Find("End Panel 1 0").localScale.x, Is.EqualTo(0.985f * 10f / 12f).Within(0.001f));
        }

        /// <summary>下限と無効値を確認し、すべての部材が一度のUndo／Redoで切り替わることを検証する。</summary>
        [Test]
        public void InvalidInputsAndUndoRedoPreserveConsistentDimensions()
        {
            var studio = OpenStudio();
            var cap = studio.transform.Find("Walls/End Panel Cap 1");
            DanceStudioDimensionsEditor.Resize(studio, new Vector2(-1f, float.NaN));
            Undo.FlushUndoRecordObjects();
            AssertDimensions(studio, 1f, 16f);
            Assert.That(cap.localScale.x, Is.EqualTo(1f).Within(0.001f));

            Undo.PerformUndo();
            AssertDimensions(studio, 12f, 16f);
            Assert.That(cap.localScale.x, Is.EqualTo(12f).Within(0.001f));

            Undo.PerformRedo();
            AssertDimensions(studio, 1f, 16f);
            Assert.That(cap.localScale.x, Is.EqualTo(1f).Within(0.001f));
        }

        /// <summary>SceneとPrefabに保存した内寸が、アセットを開き直しても復元されることを検証する。</summary>
        [Test]
        public void ResizedTransformsSurviveSavingSceneAndPrefab()
        {
            var scenePath = AssetDatabase.GenerateUniqueAssetPath("Assets/DanceLearning/Tests/EditMode/StudioResizeTest.unity");
            var prefabPath = AssetDatabase.GenerateUniqueAssetPath("Assets/DanceLearning/Tests/EditMode/StudioResizeTest.prefab");
            try
            {
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                DanceStudioDimensionsEditor.Resize(instance.GetComponent<DanceStudioDimensions>(), new Vector2(8f, 11f));
                Assert.That(EditorSceneManager.SaveScene(scene, scenePath), Is.True);

                var reopened = EditorSceneManager.OpenScene(scenePath).GetRootGameObjects().Single();
                AssertDimensions(reopened.GetComponent<DanceStudioDimensions>(), 8f, 11f);
                Assert.That(PrefabUtility.SaveAsPrefabAsset(reopened, prefabPath), Is.Not.Null);
                var contents = PrefabUtility.LoadPrefabContents(prefabPath);
                try
                {
                    AssertDimensions(contents.GetComponent<DanceStudioDimensions>(), 8f, 11f);
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(contents);
                }
            }
            finally
            {
                // 検証用アセットはシーンを閉じてから取り除く。
                ReloadMain();
                AssetDatabase.DeleteAsset(scenePath);
                AssetDatabase.DeleteAsset(prefabPath);
            }
        }

        /// <summary>奥行きの縮小と拡大の両方で、編集時の鏡面と枠が壁の内面に合うことを確認する。</summary>
        [TestCase(8f)]
        [TestCase(20f)]
        public void PreviewMirrorIsCenteredBetweenResizedWalls(float depth)
        {
            var studio = OpenStudio();
            DanceStudioDimensionsEditor.Resize(studio, new Vector2(9f, depth));
            var playback = Object.FindAnyObjectByType<DancePlayback>();
            Assert.That(playback.TryGetMirrorPreview(out var reflection, out var frame), Is.True);
            var front = studio.transform.Find("Walls/Front Wall").GetComponent<BoxCollider>();
            var frontEdge = front.transform.TransformPoint(front.center - Vector3.forward * front.size.z * 0.5f);
            var back = studio.transform.Find("Walls/Back Wall").GetComponent<BoxCollider>();
            var backEdge = back.transform.TransformPoint(back.center + Vector3.forward * back.size.z * 0.5f);
            Assert.That(Vector3.Distance(reflection.MultiplyPoint3x4(frontEdge), backEdge), Is.LessThan(0.001f));
            Assert.That(frame.First().Matrix.MultiplyVector(Vector3.right).magnitude, Is.EqualTo(9f).Within(0.001f));
        }

        /// <summary>MainのPrefabインスタンスを編集対象として取得する。</summary>
        private static DanceStudioDimensions OpenStudio()
        {
            EditorSceneManager.OpenScene(MainPath);
            return GameObject.Find("Dance Studio").GetComponent<DanceStudioDimensions>();
        }

        /// <summary>Inspectorが表示する幅と奥行きを誤差範囲内で比較する。</summary>
        private static void AssertDimensions(DanceStudioDimensions studio, float width, float depth)
        {
            Assert.That(DanceStudioDimensionsEditor.TryGetDimensions(studio, out var dimensions), Is.True);
            Assert.That(dimensions.x, Is.EqualTo(width).Within(0.001f));
            Assert.That(dimensions.y, Is.EqualTo(depth).Within(0.001f));
        }

    }
}
