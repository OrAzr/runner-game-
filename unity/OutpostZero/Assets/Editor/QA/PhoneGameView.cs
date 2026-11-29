#if UNITY_EDITOR
using System;
using System.Reflection;
using UnityEditor;

namespace OutpostZero.EditorTools
{
    /// <summary>
    /// Adds an "iPhone portrait 1170x2532" size to the Game view and selects it when the editor opens,
    /// so Play mode previews the game the way it looks on the phone. Menu: Outpost Zero/Game View: Phone Portrait.
    /// </summary>
    [InitializeOnLoad]
    public static class PhoneGameView
    {
        const string Label = "iPhone portrait 1170x2532";

        static PhoneGameView()
        {
            EditorApplication.delayCall += Apply;
        }

        [MenuItem("Outpost Zero/Game View: Phone Portrait")]
        public static void Apply()
        {
            try
            {
                var asm = typeof(EditorWindow).Assembly;
                var sizesType = asm.GetType("UnityEditor.GameViewSizes");
                var singleton = typeof(ScriptableSingleton<>).MakeGenericType(sizesType);
                var instance = singleton.GetProperty("instance").GetValue(null);
                var group = sizesType.GetMethod("GetGroup")
                    .Invoke(instance, new object[] { 0 }); // 0 = Standalone group
                var groupType = group.GetType();
                var count = (int)groupType.GetMethod("GetTotalCount").Invoke(group, null);
                var getSize = groupType.GetMethod("GetGameViewSize");
                int index = -1;
                for (int i = 0; i < count; i++)
                {
                    var s = getSize.Invoke(group, new object[] { i });
                    if ((string)s.GetType().GetProperty("baseText").GetValue(s) == Label) { index = i; break; }
                }
                if (index < 0)
                {
                    var sizeType = asm.GetType("UnityEditor.GameViewSize");
                    var enumType = asm.GetType("UnityEditor.GameViewSizeType");
                    var size = Activator.CreateInstance(sizeType, Enum.ToObject(enumType, 1), 1170, 2532, Label);
                    groupType.GetMethod("AddCustomSize").Invoke(group, new[] { size });
                    index = count;
                }
                var gameView = asm.GetType("UnityEditor.GameView");
                var windows = UnityEngine.Resources.FindObjectsOfTypeAll(gameView);
                foreach (var w in windows)
                    gameView.GetMethod("SizeSelectionCallback", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                        .Invoke(w, new object[] { index, null });
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning("[PhoneGameView] Could not set the Game view size: " + e.Message);
            }
        }
    }
}
#endif
