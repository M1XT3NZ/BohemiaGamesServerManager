using MudBlazor;

namespace BohemiaServerManager.Web.Components.Shared;

internal static class SnackbarUndoExtensions
{
    private const int UndoWindowMilliseconds = 6000;

    /// <summary>
    /// Shows "message · Undo". The caller has already hidden the item; <paramref name="commit"/> runs
    /// once the undo window closes, <paramref name="undo"/> runs instead if the person clicks Undo.
    /// </summary>
    public static void AddUndo(this ISnackbar snackbar, string message, Func<Task> undo, Func<Task> commit)
    {
        var settled = false;
        snackbar.Add(message, Severity.Normal, options =>
        {
            options.Action = "Undo";
            options.ActionColor = Color.Primary;
            options.VisibleStateDuration = UndoWindowMilliseconds;
            options.OnClick = async _ =>
            {
                if (settled)
                {
                    return;
                }

                settled = true;
                await undo();
            };
        });

        _ = CommitAfterWindowAsync();

        async Task CommitAfterWindowAsync()
        {
            await Task.Delay(UndoWindowMilliseconds + 1000);
            if (settled)
            {
                return;
            }

            settled = true;
            await commit();
        }
    }
}
