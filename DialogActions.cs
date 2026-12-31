using Avalonia.Controls;
using Avalonia.Threading;

namespace DXAdvisor;

static class DialogActions
{
    public static void Bind(Window dialog, Button commit, Button cancel, Action save)
    {
        commit.Click += (_,_) => save();
        cancel.IsCancel = true;
        cancel.Click += (_,_) => dialog.Close();
        bool pending = false;
        dialog.Closing += (_,args) =>
        {
            if (args.IsProgrammatic || args.CloseReason is not (WindowCloseReason.WindowClosing or WindowCloseReason.Undefined)) return;
            // Finish the native close request before validation can call Close(result).
            args.Cancel = true;
            if (pending) return;
            pending = true;
            Dispatcher.UIThread.Post(() =>
            {
                pending = false;
                if (dialog.IsVisible) save();
            });
        };
    }
}
