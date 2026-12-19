using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using EXray.Core;

namespace EXray.App
{
    public sealed class PickedFile { public string Name = "", Text = ""; }

    /// <summary>The program around the interface. Windows (MainForm) and Android (Phone) each have their own.</summary>
    public interface IHost
    {
        string Platform { get; }                 // "windows" or "android"
        bool Visible { get; }
        string Language { get; }                 // of the system, "fa" or anything else
        void UiOpen();                           // the page is about to get its data
        void UiReady();                          // the page has its data
        JObj WindowState2();
        void Win(string op);
        void ThemeChanged();
        void Notify(string title, string text, Action click = null);
        void Quit();

        void Open(string url);
        void OpenFolder(string path);
        string Clip();
        void SetClip(string text);
        Task<List<PickedFile>> Pick(string title, bool many);     // null when the user cancels
        Task<bool> Save(string title, string name, string text);
        /// <summary>Text of a QR code the user can see, or null when there is none.</summary>
        Task<string> Scan();
        string LanAddress();
        void Autostart(bool on);
        /// <summary>Whether a file of a release is the one that updates this copy.</summary>
        bool IsUpdate(string file);
        void Install(string file);
        /// <summary>Requests only one platform knows.</summary>
        Task<object> More(string m, JObj a);
    }

    /// <summary>How the traffic of the device gets into the local port. All members run on the UI thread.</summary>
    public interface ILink
    {
        event Action<string> Died;
        /// <summary>The programs EXray starts are inside the tunnel too, so server names have to be resolved around it.</summary>
        bool Inside { get; }
        /// <summary>Repairs what a run that ended without cleaning up left behind.</summary>
        void Recover();
        /// <summary>Asks for permissions and fills in what the configuration has to know, before the cores start.</summary>
        Task Prepare(Settings set, RunContext c, CancellationToken ct);
        /// <summary>Called when the cores are ready, also after a change of server.</summary>
        Task Up(Settings set, RunContext c, CancellationToken ct);
        void Down(Action<string> say);
    }
}
