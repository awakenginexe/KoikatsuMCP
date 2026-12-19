namespace KoikatuMakerMCP.Maker
{
    /// <summary>Single place that wires every command module into the registry. Each module exposes <c>static void Register(Plugin p)</c>.</summary>
    internal static class Modules
    {
        public static void RegisterAll(Plugin p)
        {
            MakerCommands.Register(p);
            ParamCommands.Register(p);
            Bones.BonesModule.Register(p);
            Assets.AssetCommands.Register(p);
            Assets.HairTransforms.Register();
            OutfitCommands.Register(p);
            PreviewCommands.Register(p);
            TextureCommands.Register(p); // also registers the workspace commands; do not register WorkspaceCommands separately
        }
    }
}
