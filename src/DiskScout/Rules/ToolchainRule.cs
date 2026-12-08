namespace DiskScout.Rules;

/// <summary>
/// SDK parts and tool versions that pile up: each update adds one and keeps the old. They can be
/// downloaded again, but a project may need an older one, so they are for review, removed with the
/// tool's own command rather than by deleting folders.
/// </summary>
public sealed class ToolchainRule(
    string category,
    string description,
    string action,
    string windowsCommand,
    string unixCommand,
    string[] pathTails) : ISpaceWasterRule
{
    public WasterKind Kind => WasterKind.Review;

    public string Category => category;

    public bool Matches(TreeNode node) => PathTail.EndsWithAny(node.FullPath, pathTails);

    public string GetDescription(TreeNode node) => description;

    public CleanupSuggestion CreateSuggestion(long totalSize) => new(
        Category,
        action,
        totalSize,
        OperatingSystem.IsWindows()
            ? $"Run in PowerShell: {windowsCommand}"
            : $"Run in terminal: {unixCommand}");

    private const string AndroidCommand =
        "sdkmanager --list_installed\n" +
        "         sdkmanager --uninstall \"system-images;android-<api>;<tag>;<abi>\"   (or Android Studio > Settings > SDK Manager)";

    private const string ArduinoCommand =
        "arduino-cli core list\n" +
        "         arduino-cli core uninstall <core>   (or Arduino IDE > Boards Manager > Remove)";

    private const string NvmCommand =
        "nvm list\n" +
        "         nvm uninstall <version>";

    public static IReadOnlyList<ToolchainRule> All { get; } =
    [
        new("Android SDK Images", "Android emulator system images or the emulator",
            "Uninstall Android system images (and emulators) you no longer test on",
            AndroidCommand, AndroidCommand,
            ["Android/Sdk/system-images", "Android/Sdk/emulator"]),

        new("Arduino Cores", "Arduino board cores and their toolchains",
            "Uninstall Arduino board cores you no longer use",
            ArduinoCommand, ArduinoCommand,
            ["Arduino15/packages", ".arduino15/packages"]),

        new("nvm Node Versions", "Node.js versions installed with nvm",
            "Uninstall Node.js versions no project uses any more",
            NvmCommand, NvmCommand,
            ["AppData/Roaming/nvm", ".nvm/versions"]),

        new("Azure Functions Core Tools", "Azure Functions Core Tools versions downloaded by Visual Studio",
            "Delete older Azure Functions Core Tools versions; Visual Studio downloads the version a project needs",
            "Remove-Item -Recurse -Force <older version folder>",
            "rm -rf <older version folder>",
            ["AzureFunctionsTools/Releases"]),
    ];
}
