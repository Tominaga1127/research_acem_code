using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DanceLearning.Tests
{
    /// <summary>曲内の拍境界と、Inspectorで入力するカウント設定のシーン保存を確認する。</summary>
    public sealed class DancePlaybackBeatCountTests
    {
        /// <summary>設定した開始値から、拍の境界で進み、8の次は1に戻る。</summary>
        [TestCase(0d, 7)]
        [TestCase(0.4999d, 7)]
        [TestCase(0.5d, 8)]
        [TestCase(0.9999d, 8)]
        [TestCase(1d, 1)]
        [TestCase(4d, 7)]
        public void CountProgressesAtBeatBoundaries(double songSeconds, int expectedCount)
        {
            Assert.That(DancePlayback.GetBeatCount(songSeconds, 120f, 7), Is.EqualTo(expectedCount));
        }

        /// <summary>Inspectorと同じシリアライズ項目を保存し、シーンを開き直して読み取る。</summary>
        [Test]
        public void BeatSettingsSurviveSceneSaveAndReopen()
        {
            var scenePath = AssetDatabase.GenerateUniqueAssetPath("Assets/DanceLearning/Scenes/Sandbox/Beat Settings Test.unity");
            try
            {
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
                var session = new GameObject("Dance Playback");
                session.AddComponent<AudioSource>();
                using (var settings = new SerializedObject(session.AddComponent<DancePlayback>()))
                {
                    Assert.That(settings.FindProperty("bpm").floatValue, Is.Zero);
                    Assert.That(settings.FindProperty("startCount").intValue, Is.EqualTo(1));
                    settings.FindProperty("bpm").floatValue = 120.5f;
                    settings.FindProperty("startCount").intValue = 7;
                    settings.ApplyModifiedProperties();
                }

                Assert.That(EditorSceneManager.SaveScene(scene, scenePath), Is.True);
                scene = EditorSceneManager.OpenScene(scenePath);
                var playback = scene.GetRootGameObjects()[0].GetComponent<DancePlayback>();
                using var reopenedSettings = new SerializedObject(playback);
                Assert.That(reopenedSettings.FindProperty("bpm").floatValue, Is.EqualTo(120.5f));
                Assert.That(reopenedSettings.FindProperty("startCount").intValue, Is.EqualTo(7));
            }
            finally
            {
                // 途中のアサーションで失敗しても、Mainに戻して一時アセットを片付ける。
                EditorSceneManager.OpenScene("Assets/DanceLearning/Scenes/Main.unity");
                AssetDatabase.DeleteAsset(scenePath);
            }
        }
    }
}
