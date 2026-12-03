using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace UI
{
    //Intercepts every log whose context is a component inside this GameObject hierarchy (itself and children)
    //and writes it to a single file prefixed with [<className>]. Logs must pass the context: Debug.Log(msg, this)
    [DisallowMultipleComponent]
    public class LogToFile : MonoBehaviour
    {
        //Drawn by the custom inspector as a toggle + text field. When disabled the GameObject name is used
        [SerializeField] private bool m_customFileName = false;
        [SerializeField] private string m_fileName = string.Empty;

        [Tooltip("Overwrite the file when this component is enabled, otherwise append")]
        [SerializeField] private bool m_overwrite = true;

        [Tooltip("Also forward the log to the Unity console")]
        [SerializeField] private bool m_forwardToConsole = true;

        [SerializeField] private bool m_timestamp = true;

        [Tooltip("Consecutive duplicated messages are written once with a (count) suffix")]
        [SerializeField] private bool m_collapse = true;

        //Scripts filtered out from the file, edited from the custom inspector
        [SerializeField, HideInInspector] private List<MonoBehaviour> m_excluded = new List<MonoBehaviour>();

        private StreamWriter m_writer;
        private readonly object m_lock = new object();
        private string m_pendingKey;
        private string m_pendingLine;
        private int m_pendingCount;

        private static readonly List<LogToFile> s_active = new List<LogToFile>();
        private static InterceptHandler s_handler;

        //Custom name if set, otherwise the GameObject name. Written in the project folder (Editor) or persistentDataPath (Build)
        public string FileName
        {
            get
            {
                string file = !m_customFileName || string.IsNullOrWhiteSpace(m_fileName) ? name : m_fileName.Trim();
                foreach (char c in Path.GetInvalidFileNameChars())
                    file = file.Replace(c, '_');
                return Path.HasExtension(file) ? file : file + ".log";
            }
        }

        public const string FolderName = "Logs";

        //Every LogToFile writes in the same Logs folder: project folder (Editor) or persistentDataPath (Build)
        public static string FolderPath
        {
            get
            {
                string root = Application.isEditor ? Path.GetDirectoryName(Application.dataPath) : Application.persistentDataPath;
                return Path.Combine(root, FolderName);
            }
        }

        public string FilePath => Path.Combine(FolderPath, FileName);

        public bool IsExcluded(MonoBehaviour script) => m_excluded.Contains(script);

        public void SetExcluded(MonoBehaviour script, bool excluded)
        {
            m_excluded.RemoveAll(s => s == null);
            if (excluded) { if (!m_excluded.Contains(script)) m_excluded.Add(script); }
            else m_excluded.Remove(script);
        }

#if UNITY_EDITOR
        //A LogToFile in a parent already captures this hierarchy, so this one is removed
        private void OnValidate()
        {
            if (transform.parent == null) return;

            var parent = transform.parent.GetComponentInParent<LogToFile>(true);
            if (parent == null) return;

            Debug.LogWarning($"[LogToFile] '{name}' is already captured by the LogToFile in '{parent.name}', component removed", parent);
            UnityEditor.EditorApplication.delayCall += () =>
            {
                if (this != null) UnityEditor.Undo.DestroyObjectImmediate(this);
            };
        }
#endif

        //Active LogToFile that already owns the same file, this one does not write while it is set
        public LogToFile BlockedBy { get; private set; }

        private void OnEnable()
        {
            string path = FilePath;
            BlockedBy = s_active.Find(other => string.Equals(other.FilePath, path, StringComparison.OrdinalIgnoreCase));
            if (BlockedBy != null)
            {
                Debug.LogError($"[LogToFile] '{name}' is blocked: the file '{FileName}' is already used by the LogToFile in '{BlockedBy.name}'. Rename one of the GameObjects or set a different File Name", this);
                return;
            }

            try
            {
                Directory.CreateDirectory(FolderPath);
                m_writer = new StreamWriter(path, !m_overwrite) { AutoFlush = true };
            }
            catch (Exception e)
            {
                Debug.LogException(e, this);
                return;
            }

            s_active.Add(this);
            Install();
        }

        private void OnDisable()
        {
            BlockedBy = null;
            s_active.Remove(this);
            if (s_active.Count == 0) Uninstall();

            lock (m_lock)
            {
                FlushPending();
                m_writer?.Dispose();
                m_writer = null;
            }
        }

        private static void Install()
        {
            if (s_handler != null) return;
            s_handler = new InterceptHandler(Debug.unityLogger.logHandler);
            Debug.unityLogger.logHandler = s_handler;
        }

        private static void Uninstall()
        {
            if (s_handler == null) return;
            if (Debug.unityLogger.logHandler == s_handler)
                Debug.unityLogger.logHandler = s_handler.Inner;
            s_handler = null;
        }

        //Closest LogToFile in the parents of the context (only on the main thread, Unity API)
        private static LogToFile Find(UnityEngine.Object context)
        {
            if (ReferenceEquals(context, null) || s_active.Count == 0) return null;

            try
            {
                Transform t = context is Component c ? c.transform : context is GameObject go ? go.transform : null;
                for (; t != null; t = t.parent)
                {
                    if (t.TryGetComponent<LogToFile>(out var target) && s_active.Contains(target))
                        return target;
                }
            }
            catch (UnityException)
            {
                //Logged from a background thread, Unity API not available
            }
            return null;
        }

        private void Write(LogType type, UnityEngine.Object context, string message)
        {
            if (context is MonoBehaviour script && m_excluded.Contains(script)) return;

            string prefix = $"[{context.GetType().Name}]";
            string level = type == LogType.Log ? string.Empty : $"[{type}] ";
            string time = m_timestamp ? $"{DateTime.Now:HH:mm:ss.fff} " : string.Empty;

            string key = $"{prefix} {level}{message}";

            lock (m_lock)
            {
                if (!m_collapse)
                {
                    m_writer?.WriteLine(time + key);
                    return;
                }

                if (m_pendingCount > 0 && key == m_pendingKey)
                {
                    m_pendingCount++;
                    return;
                }

                FlushPending();
                m_pendingKey = key;
                m_pendingLine = time + key;
                m_pendingCount = 1;
            }
        }

        //Must be called inside the lock
        private void FlushPending()
        {
            if (m_pendingCount == 0) return;
            m_writer?.WriteLine(m_pendingCount > 1 ? $"{m_pendingLine} ({m_pendingCount})" : m_pendingLine);
            m_pendingCount = 0;
            m_pendingKey = null;
            m_pendingLine = null;
        }

        private class InterceptHandler : ILogHandler
        {
            public readonly ILogHandler Inner;

            public InterceptHandler(ILogHandler inner) { Inner = inner; }

            public void LogFormat(LogType logType, UnityEngine.Object context, string format, params object[] args)
            {
                var target = Find(context);
                if (target != null)
                {
                    target.Write(logType, context, args == null || args.Length == 0 ? format : string.Format(format, args));
                    if (!target.m_forwardToConsole) return;
                }
                Inner.LogFormat(logType, context, format, args);
            }

            public void LogException(Exception exception, UnityEngine.Object context)
            {
                var target = Find(context);
                if (target != null)
                {
                    target.Write(LogType.Exception, context, exception.ToString());
                    if (!target.m_forwardToConsole) return;
                }
                Inner.LogException(exception, context);
            }
        }
    }
}
