using UnityEngine;

namespace EarthUnscripted
{
    /// <summary>
    /// Layout-based counterparts of the shared focus-aware controls. Developer and
    /// AI option panels use these rather than bypassing controller navigation.
    /// Rectangles come from Unity's layout pass, preserving their displayed order.
    /// </summary>
    public static class ControllerLayoutGUI
    {
        /// <summary>Bounded scroll area with the same focus/auto-scroll registration as fixed menus.</summary>
        public static Vector2 BeginScrollView(Rect viewport,Vector2 position,float contentHeight,float contentWidth)
        {
            position=ControllerMenuGUI.BeginScrollView(viewport,position,new Rect(0,0,contentWidth,contentHeight));
            // The caller closes any header/footer layout area before entering.
            // Unity does not support nested GUILayout.BeginArea blocks. The
            // fixed viewport also avoids zero-width Layout placeholders.
            GUILayout.BeginArea(new Rect(0,0,contentWidth,contentHeight));
            return position;
        }
        public static void EndScrollView(){GUILayout.EndArea();ControllerMenuGUI.EndScrollView();}
        static Rect Row(float height,params GUILayoutOption[] options)
            =>GUILayoutUtility.GetRect(10,10000,height,height,options);
        public static bool Button(string label,params GUILayoutOption[] options)
            =>ControllerMenuGUI.Button(Row(32,options),label);
        public static int Toolbar(int selected,string[] labels,params GUILayoutOption[] options)
            =>ControllerMenuGUI.Toolbar(Row(34,options),selected,labels);
        public static int SelectionGrid(int selected,string[] labels,int columns,params GUILayoutOption[] options)
        {
            float height=Mathf.Ceil(labels.Length/(float)columns)*34;
            return ControllerMenuGUI.SelectionGrid(Row(height,options),selected,labels,columns);
        }
        public static bool Toggle(bool value,string label,params GUILayoutOption[] options)
            =>InterfaceTheme.CheckBox(Row(30,options),value,label);
        public static string TextField(string value,int maximum,params GUILayoutOption[] options)
            =>ControllerMenuGUI.TextField(Row(30,options),value,maximum);
        public static string TextField(string value,params GUILayoutOption[] options)
            =>TextField(value,4096,options);
        public static float HorizontalSlider(float value,float minimum,float maximum,params GUILayoutOption[] options)
            =>ControllerMenuGUI.HorizontalSlider(Row(24,options),value,minimum,maximum);
    }
}
