using Muninn.Core.Directing;

namespace Muninn.Server;

public sealed record ShaderSaveParams(string Kind, string Label, string Glsl);

public sealed record ShaderImportParams(string Path);

public sealed record ShaderIdParams(string Id);

/// <summary>"Mis efectos": transitions and image effects the user imports as GLSL files, and pictures (PNG, JPG) that become luma transitions.</summary>
public sealed partial class AppMethods
{
    private void RegisterShaders(RpcDispatcher rpc)
    {
        rpc.Register("shaders.list", _ => Task.FromResult<object?>(new { shaders = UserShaders.List(), folder = UserShaders.Directory }));
        rpc.Register("shaders.save", ctx =>
        {
            var p = ctx.Get<ShaderSaveParams>();
            try
            {
                return Task.FromResult<object?>(new { shader = UserShaders.Save(p.Kind, p.Label, p.Glsl) });
            }
            catch (ArgumentException ex)
            {
                throw new RpcException(-32602, ex.Message);
            }
        });
        rpc.Register("shaders.import", ctx =>
        {
            var p = ctx.Get<ShaderImportParams>();
            RequireFile(p.Path);
            if (UserShaders.IsImage(p.Path))
            {
                try
                {
                    return Task.FromResult<object?>(new { shader = UserShaders.SaveMask(p.Path, UserShaders.LabelFor(string.Empty, p.Path)) });
                }
                catch (ArgumentException ex)
                {
                    throw new RpcException(-32602, ex.Message);
                }
            }

            var info = new FileInfo(p.Path);
            if (info.Length > UserShaders.MaxChars * 4)
            {
                throw new RpcException(-32602, "El fichero es demasiado grande.");
            }

            var glsl = File.ReadAllText(p.Path);
            var kind = UserShaders.DetectKind(glsl) ?? throw new RpcException(-32602, "No encuentro «vec4 transition(vec2 uv)» ni «vec4 effect(vec2 uv)» en el fichero.");
            try
            {
                return Task.FromResult<object?>(new { shader = UserShaders.Save(kind, UserShaders.LabelFor(glsl, p.Path), glsl) });
            }
            catch (ArgumentException ex)
            {
                throw new RpcException(-32602, ex.Message);
            }
        });
        rpc.Register("shaders.delete", ctx =>
        {
            var p = ctx.Get<ShaderIdParams>();
            return Task.FromResult<object?>(new { deleted = UserShaders.Delete(p.Id) });
        });
    }
}
