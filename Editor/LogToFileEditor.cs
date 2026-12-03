using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace UI
{
    //Lists every script in the hierarchy whose logs will be written to the file
    [CustomEditor(typeof(LogToFile))]
    public class LogToFileEditor : UnityEditor.Editor
    {
        private const string k_customFileName = "m_customFileName";
        private const string k_fileName = "m_fileName";

        private bool m_includeInactive = true;
        private bool m_expanded = true;
        private string m_search = string.Empty;
        private UnityEditor.IMGUI.Controls.SearchField m_searchField;
        private readonly List<MonoBehaviour> m_scripts = new List<MonoBehaviour>();
        private readonly List<MonoBehaviour> m_rows = new List<MonoBehaviour>();
        private ReorderableList m_list;

        public override void OnInspectorGUI()
        {
            var target = (LogToFile)this.target;

            serializedObject.Update();
            DrawFileName(target);
            DrawPropertiesExcluding(serializedObject, "m_Script", k_customFileName, k_fileName);
            serializedObject.ApplyModifiedProperties();

            DrawDuplicateWarning(target);

            EditorGUILayout.Space();
            EditorGUILayout.SelectableLabel(target.FilePath, EditorStyles.miniLabel, GUILayout.Height(EditorGUIUtility.singleLineHeight));
            using (new EditorGUILayout.HorizontalScope())
            {
                bool exists = File.Exists(target.FilePath);
                using (new EditorGUI.DisabledScope(!exists))
                {
                    if (GUILayout.Button("Open File"))
                        EditorUtility.OpenWithDefaultApp(target.FilePath);
                }

                if (GUILayout.Button("Open Folder"))
                {
                    if (exists) EditorUtility.RevealInFinder(target.FilePath);
                    else
                    {
                        Directory.CreateDirectory(LogToFile.FolderPath);
                        EditorUtility.OpenWithDefaultApp(LogToFile.FolderPath);
                    }
                }

                using (new EditorGUI.DisabledScope(!exists))
                {
                    var copy = EditorGUIUtility.IconContent("Clipboard");
                    copy.tooltip = "Copy the whole log to the clipboard";
                    if (GUILayout.Button(copy, GUILayout.Width(28f), GUILayout.Height(EditorGUIUtility.singleLineHeight + 2f)))
                        CopyToClipboard(target.FilePath);

                    //The file is in use while playing, it can only be deleted in edit mode
                    using (new EditorGUI.DisabledScope(Application.isPlaying))
                    {
                        var trash = EditorGUIUtility.IconContent("TreeEditor.Trash");
                        trash.tooltip = "Delete the log file";
                        if (GUILayout.Button(trash, GUILayout.Width(28f), GUILayout.Height(EditorGUIUtility.singleLineHeight + 2f))
                            && EditorUtility.DisplayDialog("Delete log", $"Delete '{target.FileName}'?", "Delete", "Cancel"))
                        {
                            File.Delete(target.FilePath);
                        }
                    }
                }
            }

            EditorGUILayout.Space();
            m_includeInactive = EditorGUILayout.Toggle("Include inactive", m_includeInactive);

            //Filters by class name or GameObject name. The All/None button only affects the filtered scripts
            m_scripts.Clear();
            foreach (var script in Collect(target, m_includeInactive))
            {
                if (Matches(script, m_search)) m_scripts.Add(script);
            }

            //The first row of the list is the search field
            m_rows.Clear();
            m_rows.Add(null);
            m_rows.AddRange(m_scripts);

            if (m_list == null)
            {
                m_list = new ReorderableList(m_rows, typeof(MonoBehaviour), false, true, false, false)
                {
                    elementHeight = EditorGUIUtility.singleLineHeight + 4f,
                    drawHeaderCallback = DrawHeader,
                    drawElementCallback = DrawElement,
                };
            }

            if (m_expanded)
            {
                m_list.DoLayoutList();
            }
            else
            {
                var rect = GUILayoutUtility.GetRect(0f, m_list.headerHeight, GUILayout.ExpandWidth(true));
                if (Event.current.type == EventType.Repaint)
                    ReorderableList.defaultBehaviours.DrawHeaderBackground(rect);
                DrawHeader(new Rect(rect.x + 6f, rect.y + 1f, rect.width - 12f, rect.height - 2f));
            }

            EditorGUILayout.HelpBox("Only logs that pass the context are captured: Debug.Log(msg, this)", MessageType.Info);
        }

        private static bool Matches(MonoBehaviour script, string search)
        {
            if (string.IsNullOrWhiteSpace(search)) return true;
            search = search.Trim();
            return script.GetType().Name.IndexOf(search, System.StringComparison.OrdinalIgnoreCase) >= 0
                || script.name.IndexOf(search, System.StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void DrawHeader(Rect rect)
        {
            var count = $"{m_scripts.Count} items";
            float width = EditorStyles.miniLabel.CalcSize(new GUIContent(count)).x;

            var owner = (LogToFile)target;
            bool allEnabled = m_scripts.TrueForAll(s => !owner.IsExcluded(s));
            const float buttonWidth = 40f;
            var buttonRect = new Rect(rect.xMax - width - buttonWidth - 6f, rect.y + 1f, buttonWidth, rect.height - 2f);
            if (GUI.Button(buttonRect, allEnabled ? "None" : "All", EditorStyles.miniButton))
            {
                Undo.RecordObject(owner, allEnabled ? "Disable All Logged Scripts" : "Enable All Logged Scripts");
                foreach (var s in m_scripts) owner.SetExcluded(s, allEnabled);
                EditorUtility.SetDirty(owner);
            }

            var foldoutRect = new Rect(rect.x + 10f, rect.y, rect.width - width - buttonWidth - 16f, rect.height);
            m_expanded = EditorGUI.Foldout(foldoutRect, m_expanded, "Logged Scripts", true);
            EditorGUI.LabelField(new Rect(rect.xMax - width, rect.y, width, rect.height), count, EditorStyles.miniLabel);
        }

        private void DrawElement(Rect rect, int index, bool isActive, bool isFocused)
        {
            rect.y += 2f;
            rect.height = EditorGUIUtility.singleLineHeight;

            if (index == 0)
            {
                m_searchField ??= new UnityEditor.IMGUI.Controls.SearchField();
                m_search = m_searchField.OnGUI(rect, m_search);
                return;
            }

            var script = m_rows[index];
            if (script == null) return;

            var owner = (LogToFile)target;
            bool enabled = !owner.IsExcluded(script);
            var toggleRect = new Rect(rect.x, rect.y, 16f, rect.height);
            bool newEnabled = EditorGUI.Toggle(toggleRect, enabled);
            if (newEnabled != enabled)
            {
                Undo.RecordObject(owner, "Toggle Logged Script");
                owner.SetExcluded(script, !newEnabled);
                EditorUtility.SetDirty(owner);
            }
            rect.xMin += 20f;

            const float labelWidth = 150f;
            var labelRect = new Rect(rect.x, rect.y, labelWidth, rect.height);
            var fieldRect = new Rect(rect.x + labelWidth + 4f, rect.y, rect.width - labelWidth - 4f, rect.height);

            using (new EditorGUI.DisabledScope(!newEnabled || !script.isActiveAndEnabled))
                EditorGUI.LabelField(labelRect, new GUIContent($"[{script.GetType().Name}]", GetPath(owner.transform, script.transform)));

            //Read only: changes are ignored, clicking pings the object
            EditorGUI.ObjectField(fieldRect, script, typeof(MonoBehaviour), true);
        }

        //Shared read so it also works while the file is being written in play mode
        private static void CopyToClipboard(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = new StreamReader(stream))
                EditorGUIUtility.systemCopyBuffer = reader.ReadToEnd();
        }

        //Toggle + text field: when the toggle is off the default name (GameObject name) is shown read only
        private void DrawFileName(LogToFile owner)
        {
            var custom = serializedObject.FindProperty(k_customFileName);
            var fileName = serializedObject.FindProperty(k_fileName);

            var rect = EditorGUILayout.GetControlRect();
            rect = EditorGUI.PrefixLabel(rect, new GUIContent("File Name", "Enable to customize the file name, otherwise the GameObject name is used"));

            var toggleRect = new Rect(rect.x, rect.y, 18f, rect.height);
            var fieldRect = new Rect(rect.x + 20f, rect.y, rect.width - 20f, rect.height);

            int indent = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;
            custom.boolValue = EditorGUI.Toggle(toggleRect, custom.boolValue);
            if (custom.boolValue)
            {
                fileName.stringValue = EditorGUI.TextField(fieldRect, fileName.stringValue);
            }
            else
            {
                using (new EditorGUI.DisabledScope(true))
                    EditorGUI.TextField(fieldRect, owner.name);
            }
            EditorGUI.indentLevel = indent;
        }

        //Two LogToFile with the same file: only the first one enabled writes, the other is blocked
        private static void DrawDuplicateWarning(LogToFile owner)
        {
            if (owner.BlockedBy != null)
            {
                EditorGUILayout.HelpBox($"BLOCKED: the file is already used by the LogToFile in '{owner.BlockedBy.name}'. This component is not writing", MessageType.Error);
                if (GUILayout.Button("Select blocker")) Selection.activeObject = owner.BlockedBy.gameObject;
                return;
            }

            foreach (var other in FindObjectsOfType<LogToFile>(true))
            {
                if (other == owner || !string.Equals(other.FilePath, owner.FilePath, System.StringComparison.OrdinalIgnoreCase)) continue;

                string message = Application.isPlaying
                    ? $"The LogToFile in '{other.name}' uses the same file and is blocked by this one"
                    : $"The LogToFile in '{other.name}' uses the same file. Only the first one enabled will write, the other will be blocked";
                EditorGUILayout.HelpBox(message, MessageType.Warning);
                if (GUILayout.Button($"Select '{other.name}'")) Selection.activeObject = other.gameObject;
            }
        }

        //Same rule as runtime: the closest LogToFile in the parents owns the script
        private static List<MonoBehaviour> Collect(LogToFile owner, bool includeInactive)
        {
            var result = new List<MonoBehaviour>();
            foreach (var script in owner.GetComponentsInChildren<MonoBehaviour>(includeInactive))
            {
                if (script == null || script is LogToFile) continue;
                if (script.GetComponentInParent<LogToFile>(true) != owner) continue;
                result.Add(script);
            }
            return result;
        }

        private static string GetPath(Transform root, Transform t)
        {
            string path = t.name;
            while (t != root && t.parent != null)
            {
                t = t.parent;
                path = $"{t.name}/{path}";
            }
            return path;
        }
    }
}
