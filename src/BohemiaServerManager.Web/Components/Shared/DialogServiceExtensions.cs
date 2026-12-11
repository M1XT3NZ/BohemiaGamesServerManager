using MudBlazor;

namespace BohemiaServerManager.Web.Components.Shared;

internal static class DialogServiceExtensions
{
    /// <summary>
    /// Modal confirmation: the dialog takes focus, Escape cancels and focus returns to the trigger.
    /// The title names the action and object; the yes button repeats the action.
    /// </summary>
    public static async Task<bool> ConfirmAsync(this IDialogService dialogs, string title, string message, string yesText) =>
        await dialogs.ShowMessageBoxAsync(title, message, yesText: yesText, cancelText: "Cancel") == true;
}
