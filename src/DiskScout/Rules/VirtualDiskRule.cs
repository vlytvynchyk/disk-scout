namespace DiskScout.Rules;

/// <summary>
/// Virtual machine disks: Hyper-V, VMware, VirtualBox and QEMU images. Only files of 100 MB or more
/// are tree nodes, so only those reach this rule. WSL's disks, Docker's docker_data.vhdx and the disk
/// images apps keep in their package data are claimed by their own rules first.
/// </summary>
public class VirtualDiskRule : ISpaceWasterRule
{
    private static readonly string[] Extensions = [".vhdx", ".avhdx", ".vhd", ".vmdk", ".vdi", ".qcow2"];

    /// <summary>A disk can belong to a VM, be a checkpoint, or be mounted as a drive (a Dev Drive can be a .vhdx).</summary>
    public WasterKind Kind => WasterKind.Review;

    public string Category => "Virtual Machine Disks";

    public RuleTarget Target => RuleTarget.File;

    public bool Matches(TreeNode node) => IsDiskImage(node);

    public static bool IsDiskImage(TreeNode node) =>
        Extensions.Any(e => node.Name.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    public string GetDescription(TreeNode node) =>
        node.Name.EndsWith(".avhdx", StringComparison.OrdinalIgnoreCase)
            ? "Hyper-V checkpoint (differencing disk)"
            : "Virtual machine disk";

    public CleanupSuggestion CreateSuggestion(long totalSize) => new(
        Category,
        "Remove virtual disks of VMs you no longer use; check first which ones VMs use and which are mounted as drives",
        totalSize,
        OperatingSystem.IsWindows()
            ? "Run in PowerShell as Administrator: Get-VM | Get-VMHardDiskDrive | Select-Object VMName, Path\n" +
              "         Get-VHD -Path <file>   (Attached: True means it is mounted, for example as a Dev Drive)\n" +
              "         Remove Hyper-V checkpoints with Remove-VMSnapshot, never by deleting .avhdx files"
            : "Run in terminal: VBoxManage list hdds   (VirtualBox)\n" +
              "         virsh domblklist <vm>   (libvirt and QEMU)");
}
