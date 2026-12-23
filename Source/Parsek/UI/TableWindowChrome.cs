using System;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// A read-only table window on the shared <see cref="LogTableWindowFrame"/> (placement,
    /// resize, scaled window call, position log, camera input lock) plus the house footer:
    /// the hover strip, then the full-width Close, then the resize handle and the drag area.
    /// <para>The owner keeps its open state and its body: it calls <see cref="Draw"/> only
    /// while open, passes the body drawer, and is told about a Close click through the
    /// callback it handed the constructor. The owner also constructs the
    /// <see cref="TooltipEchoBox"/>, so the strip height stays declared in the window's own
    /// file, where <c>TooltipEchoBudgetTests</c> reads it.</para>
    /// </summary>
    internal sealed class TableWindowChrome
    {
        private readonly ParsekUI parentUI;
        private readonly LogTableWindowFrame frame;
        private readonly Func<Rect, Rect> firstOpenRect;
        private readonly TooltipEchoBox tooltipEcho;
        private readonly Action onClose;
        private readonly GUI.WindowFunction windowFunction;

        // The owner's body drawer from the last Draw. Kept in a field rather than cleared
        // after the window call: IMGUI may run the window function after Draw returns.
        private Action drawBody;

        internal TableWindowChrome(
            ParsekUI parentUI,
            string windowIdKey,
            string inputLockId,
            string positionLogName,
            string resizeLogName,
            float minWidth,
            float minHeight,
            Func<Rect, Rect> firstOpenRect,
            TooltipEchoBox tooltipEcho,
            Action onClose)
        {
            this.parentUI = parentUI;
            frame = new LogTableWindowFrame(
                windowIdKey, inputLockId, resizeLogName, positionLogName, minWidth, minHeight);
            this.firstOpenRect = firstOpenRect;
            this.tooltipEcho = tooltipEcho;
            this.onClose = onClose;
            windowFunction = DrawWindow;
        }

        /// <summary>
        /// The live window rect (<see cref="LogTableWindowFrame.WindowRect"/>). Writable from
        /// outside the draw pass (the owner's <c>WindowRectForTesting</c>): a commanded rect of
        /// width 1 or more suppresses the first-open placement rather than being overwritten.
        /// </summary>
        internal Rect WindowRect
        {
            get { return frame.WindowRect; }
            set { frame.WindowRect = value; }
        }

        /// <summary>
        /// Draws the window through the frame, placed on first open beside
        /// <paramref name="mainWindowRect"/>, with <paramref name="drawBody"/> and the footer
        /// inside it. The owner calls it only while open.
        /// </summary>
        /// <param name="windowStyle">Of a window that does not wear Parsek's own; null for one that does.</param>
        internal void Draw(Rect mainWindowRect, string title, Action drawBody, GUIStyle windowStyle = null)
        {
            this.drawBody = drawBody;
            frame.Draw(parentUI, firstOpenRect(mainWindowRect), title, windowFunction, windowStyle);
        }

        /// <summary>Drops the camera input lock if this window holds it.</summary>
        internal void ReleaseInputLock()
        {
            frame.ReleaseInputLock();
        }

        private void DrawWindow(int windowID)
        {
            drawBody?.Invoke();

            // Hover-help strip, drawn after the body so the live GUI.tooltip read sees a
            // hovered cell, and directly above Close (the house ordering).
            tooltipEcho.Draw();

            // Full-width Close, matching the other Parsek windows.
            if (GUILayout.Button("Close"))
                onClose();

            frame.DrawResizeHandleAndDrag();
        }
    }
}
