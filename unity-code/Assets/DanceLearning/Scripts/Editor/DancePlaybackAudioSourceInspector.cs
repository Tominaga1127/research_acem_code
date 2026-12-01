using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace DanceLearning.Editor
{
    /// <summary>楽曲用のAudio Sourceに、ダンスの拍設定を追加する。</summary>
    [CustomEditor(typeof(AudioSource))]
    [CanEditMultipleObjects]
    internal sealed class DancePlaybackAudioSourceInspector : UnityEditor.Editor
    {
        private static readonly Type BuiltInInspectorType = TypeCache.GetTypesDerivedFrom<UnityEditor.Editor>()
            .FirstOrDefault(type => type.FullName == "UnityEditor.AudioSourceInspector");
        private static readonly MethodInfo BuiltInSceneGui = BuiltInInspectorType?.GetMethod(
            "OnSceneGUI", BindingFlags.Instance | BindingFlags.NonPublic);

        private UnityEditor.Editor builtInInspector;
        private Action drawBuiltInSceneGui;

        /// <summary>Unity標準のエディタを作り、Inspectorとシーン上の距離ハンドルに使う。</summary>
        private void OnEnable()
        {
            if (BuiltInInspectorType == null)
                return;

            builtInInspector = CreateEditor(targets, BuiltInInspectorType);
            if (builtInInspector != null && BuiltInSceneGui != null)
                drawBuiltInSceneGui = (Action)BuiltInSceneGui.CreateDelegate(typeof(Action), builtInInspector);
        }

        /// <summary>拍設定をAudio Sourceの冒頭に表示し、続けてUnity標準の設定を描く。</summary>
        public override void OnInspectorGUI()
        {
            DrawBeatSettings();
            // Unityの更新で標準エディタを参照できない場合も、音源の項目は編集可能にする。
            if (builtInInspector != null)
                builtInInspector.OnInspectorGUI();
            else
                DrawDefaultInspector();
        }

        /// <summary>単独選択された楽曲用の音源に、再生側が保持する設定を描く。</summary>
        private void DrawBeatSettings()
        {
            // 複数選択や別の音源では、標準のInspectorだけを使う。
            if (targets.Length != 1 || target is not AudioSource source ||
                !source.TryGetComponent<DancePlayback>(out var playback) ||
                source != playback.GetComponent<AudioSource>())
                return;

            using var settings = new SerializedObject(playback);
            EditorGUILayout.PropertyField(settings.FindProperty("bpm"),
                new GUIContent("BPM", "一定テンポのBPM。0は未設定。"));
            EditorGUILayout.PropertyField(settings.FindProperty("startCount"),
                new GUIContent("開始カウント", "曲の先頭に表示するカウント。"));
            settings.ApplyModifiedProperties();
            EditorGUILayout.Space();
        }

        /// <summary>音源の距離を編集するUnity標準のシーン操作を呼び出す。</summary>
        private void OnSceneGUI() => drawBuiltInSceneGui?.Invoke();

        /// <summary>Unity標準の音源エディタが要求する再描画を引き継ぐ。</summary>
        public override bool RequiresConstantRepaint() =>
            builtInInspector != null && builtInInspector.RequiresConstantRepaint();

        /// <summary>Inspectorが閉じられたときに、内側のエディタを破棄する。</summary>
        private void OnDisable()
        {
            drawBuiltInSceneGui = null;
            if (builtInInspector != null)
                DestroyImmediate(builtInInspector);
        }
    }
}
