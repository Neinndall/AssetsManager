using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using AssetsManager.Views.Dialogs;

namespace AssetsManager.Services.Core
{
    public class CustomMessageBoxService
    {
        private readonly IServiceProvider _serviceProvider;

        public CustomMessageBoxService(IServiceProvider serviceProvider)
        {
            _serviceProvider = serviceProvider;
        }

        public async Task<bool?> ShowYesNoAsync(
            string title,
            string message,
            Window owner,
            CustomMessageBoxIcon icon = CustomMessageBoxIcon.Question)
        {
            return await ShowDialogInternalAsync(title, message, owner, CustomMessageBoxButtons.YesNo, icon);
        }

        public virtual Task ShowInfoAsync(
            string title,
            string message,
            Window owner,
            CustomMessageBoxIcon icon = CustomMessageBoxIcon.Info)
            => ShowDialogInternalAsync(title, message, owner, CustomMessageBoxButtons.OK, icon);

        public Task ShowSuccessAsync(
            string title,
            string message,
            Window owner,
            CustomMessageBoxIcon icon = CustomMessageBoxIcon.Success)
            => ShowDialogInternalAsync(title, message, owner, CustomMessageBoxButtons.OK, icon);

        public virtual Task ShowErrorAsync(
            string title,
            string message,
            Window owner,
            CustomMessageBoxIcon icon = CustomMessageBoxIcon.Error)
            => ShowDialogInternalAsync(title, message, owner, CustomMessageBoxButtons.OK, icon);

        public Task ShowWarningAsync(
            string title,
            string message,
            Window owner,
            CustomMessageBoxIcon icon = CustomMessageBoxIcon.Warning)
            => ShowDialogInternalAsync(title, message, owner, CustomMessageBoxButtons.OK, icon);

        public void ShowInfo(string title, string message, Window owner, CustomMessageBoxIcon icon = CustomMessageBoxIcon.Info)
            => _ = ShowInfoAsync(title, message, owner, icon);

        public void ShowSuccess(string title, string message, Window owner, CustomMessageBoxIcon icon = CustomMessageBoxIcon.Success)
            => _ = ShowSuccessAsync(title, message, owner, icon);

        public void ShowError(string title, string message, Window owner, CustomMessageBoxIcon icon = CustomMessageBoxIcon.Error)
            => _ = ShowErrorAsync(title, message, owner, icon);

        public void ShowWarning(string title, string message, Window owner, CustomMessageBoxIcon icon = CustomMessageBoxIcon.Warning)
            => _ = ShowWarningAsync(title, message, owner, icon);

        private async Task<bool?> ShowDialogInternalAsync(
            string title,
            string message,
            Window owner,
            CustomMessageBoxButtons buttons,
            CustomMessageBoxIcon icon)
        {
            return await Dispatcher.UIThread.InvokeAsync(async () =>
            {
                var dialog = _serviceProvider.GetRequiredService<ConfirmationDialog>();
                dialog.Initialize(title, message, buttons, icon);

                var resolvedOwner = owner ?? App.MainWindowInstance;
                if (resolvedOwner != null && resolvedOwner.IsVisible)
                {
                    return await dialog.ShowDialog<bool?>(resolvedOwner);
                }

                var tcs = new TaskCompletionSource<bool?>();
                dialog.Closed += (_, _) => tcs.TrySetResult(dialog.Result);
                dialog.Show();
                return await tcs.Task;
            });
        }
    }
}
