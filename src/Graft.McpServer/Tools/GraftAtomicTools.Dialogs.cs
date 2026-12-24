using System.ComponentModel;
using System.Text.Json.Nodes;
using Graft.McpServer.Security;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Graft.McpServer.Tools;

/// <summary>
/// Open/save file, folder, and MessageBox dialog seam MCP tools.
/// </summary>
public sealed partial class GraftAtomicTools
{
    /// <summary>
    /// Arms the next Graft OpenFile seam with a file path (OK, one-shot).
    /// </summary>
    /// <param name="path">File path to return.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_arm_open_file")]
    [Description("Arm the next OpenFileDialog.ShowDialog (RunDialog seam) to return a path (one-shot).")]
    public partial Task<CallToolResult> ArmOpenFile(
        [Description("File path to return (inside the allowed roots).")] string path,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var fullPath = McpPathPolicy.EnsureAllowed(path, "path");
                await session.ArmOpenFileAsync(fullPath, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(new JsonObject { ["path"] = fullPath });
            },
            cancellationToken
        );

    /// <summary>
    /// Arms the next Graft OpenFile seam as cancel (one-shot).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_arm_open_file_cancel")]
    [Description("Arm the next OpenFileDialog.ShowDialog (RunDialog seam) as cancel (one-shot).")]
    public partial Task<CallToolResult> ArmOpenFileCancel(CancellationToken cancellationToken = default) =>
        WithSessionAsync(
            async session =>
            {
                await session.ArmOpenFileCancelAsync(cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(new JsonObject { ["canceled"] = true });
            },
            cancellationToken
        );

    /// <summary>
    /// Arms the next Graft SaveFile seam with a file path (OK, one-shot).
    /// </summary>
    /// <param name="path">File path to return.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_arm_save_file")]
    [Description("Arm the next SaveFileDialog.ShowDialog (RunDialog seam) to return a path (one-shot).")]
    public partial Task<CallToolResult> ArmSaveFile(
        [Description("File path to return (inside the allowed roots).")] string path,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var fullPath = McpPathPolicy.EnsureAllowed(path, "path");
                await session.ArmSaveFileAsync(fullPath, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(new JsonObject { ["path"] = fullPath });
            },
            cancellationToken
        );

    /// <summary>
    /// Arms the next Graft SaveFile seam as cancel (one-shot).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_arm_save_file_cancel")]
    [Description("Arm the next SaveFileDialog.ShowDialog (RunDialog seam) as cancel (one-shot).")]
    public partial Task<CallToolResult> ArmSaveFileCancel(CancellationToken cancellationToken = default) =>
        WithSessionAsync(
            async session =>
            {
                await session.ArmSaveFileCancelAsync(cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(new JsonObject { ["canceled"] = true });
            },
            cancellationToken
        );

    /// <summary>
    /// Arms the next Graft OpenFolder seam with a folder path (OK, one-shot).
    /// </summary>
    /// <param name="path">Folder path to return.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_arm_open_folder")]
    [Description("Arm the next OpenFolderDialog.ShowDialog (RunDialog seam) to return a folder path (one-shot).")]
    public partial Task<CallToolResult> ArmOpenFolder(
        [Description("Folder path to return (inside the allowed roots).")] string path,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                var fullPath = McpPathPolicy.EnsureAllowed(path, "path");
                await session.ArmOpenFolderAsync(fullPath, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(new JsonObject { ["path"] = fullPath });
            },
            cancellationToken
        );

    /// <summary>
    /// Arms the next Graft OpenFolder seam as cancel (one-shot).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_arm_open_folder_cancel")]
    [Description("Arm the next OpenFolderDialog.ShowDialog (RunDialog seam) as cancel (one-shot).")]
    public partial Task<CallToolResult> ArmOpenFolderCancel(CancellationToken cancellationToken = default) =>
        WithSessionAsync(
            async session =>
            {
                await session.ArmOpenFolderCancelAsync(cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(new JsonObject { ["canceled"] = true });
            },
            cancellationToken
        );

    /// <summary>
    /// Arms the next Graft OpenFile seam with multiple file paths (OK, one-shot).
    /// </summary>
    /// <param name="paths">File paths to return when <c>Multiselect</c> is enabled.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_arm_open_files")]
    [Description("Arm the next OpenFileDialog.ShowDialog (RunDialog seam) to return multiple paths when Multiselect is enabled (one-shot).")]
    public partial Task<CallToolResult> ArmOpenFiles(
        [Description("File paths to return (inside the allowed roots).")] string[] paths,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                if (paths is null || paths.Length == 0)
                {
                    throw new ArgumentException("At least one path is required.", nameof(paths));
                }

                var allowedPaths = new string[paths.Length];
                for (var i = 0; i < paths.Length; i++)
                {
                    allowedPaths[i] = McpPathPolicy.EnsureAllowed(paths[i], $"paths[{i}]");
                }

                await session.ArmOpenFileAsync(allowedPaths, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(new JsonObject { ["paths"] = new JsonArray(allowedPaths.Select(p => JsonValue.Create(p)).ToArray()) });
            },
            cancellationToken
        );

    /// <summary>
    /// Arms the next MessageBox.Show with a MessageBoxResult (one-shot).
    /// </summary>
    /// <param name="result">MessageBoxResult name: None, OK, Cancel, Yes, or No.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_arm_message_box")]
    [Description("Arm the next MessageBox.Show to return a MessageBoxResult (None/OK/Cancel/Yes/No, one-shot).")]
    public partial Task<CallToolResult> ArmMessageBox(
        [Description("MessageBoxResult name: None, OK, Cancel, Yes, or No.")] string result,
        CancellationToken cancellationToken = default
    ) =>
        WithSessionAsync(
            async session =>
            {
                await session.ArmMessageBoxAsync(result, cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(new JsonObject { ["result"] = result });
            },
            cancellationToken
        );

    /// <summary>
    /// Returns the payload captured from the most recent intercepted <c>MessageBox.Show</c> call.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_get_last_message_box")]
    [Description("Return the text, caption, button, and icon captured from the most recent intercepted MessageBox.Show call.")]
    public partial Task<CallToolResult> GetLastMessageBox(CancellationToken cancellationToken = default) =>
        WithSessionAsync(
            async session =>
            {
                var capture = await session.GetLastMessageBoxAsync(cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(
                    capture is null
                        ? new JsonObject { ["captured"] = false }
                        : new JsonObject
                        {
                            ["captured"] = true,
                            ["text"] = capture.Text,
                            ["caption"] = capture.Caption,
                            ["button"] = capture.Button,
                            ["icon"] = capture.Icon,
                        }
                );
            },
            cancellationToken
        );

    /// <summary>
    /// Returns the pending arm status of the OpenFile, SaveFile, OpenFolder, and MessageBox test seams without consuming them.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JSON tool result.</returns>
    [McpServerTool(Name = "graft_get_dialog_arms")]
    [Description("Return whether OpenFile, SaveFile, OpenFolder, or MessageBox test seams still have pending unconsumed arms.")]
    public partial Task<CallToolResult> GetDialogArms(CancellationToken cancellationToken = default) =>
        WithSessionAsync(
            async session =>
            {
                var result = await session.GetPendingDialogArmsAsync(cancellationToken).ConfigureAwait(false);
                return ToolResults.Ok(
                    new JsonObject
                    {
                        ["openFile"] = result.OpenFile,
                        ["saveFile"] = result.SaveFile,
                        ["openFolder"] = result.OpenFolder,
                        ["messageBox"] = result.MessageBox,
                        ["pendingCount"] = result.PendingCount,
                    }
                );
            },
            cancellationToken
        );
}
