using Muninn.Core.Localization;
using Muninn.Core.Directing;
using Muninn.Core.Pipeline;

namespace Muninn.Server;

public sealed record ShaderSaveParams(string Kind, string Label, string Glsl, bool Strict = false);

public sealed record ShaderCompileParams(string Kind, string Glsl, bool Strict = false);

public sealed record ShaderImportParams(string Path);

public sealed record ShaderIdParams(string Id);

/// <summary>"Mis efectos": transitions and image effects the user imports as GLSL files, and pictures (PNG, JPG) that become luma transitions.</summary>
public sealed partial class AppMethods
{
    private void RegisterShaders(RpcDispatcher rpc)
    {
        rpc.Register("shaders.list", _ => Task.FromResult<object?>(new { shaders = UserShaders.List(), folder = UserShaders.Directory }));
        rpc.Register("shaders.compile", async ctx =>
        {
            // for who has no graphics card at hand: the app compiles in its own window
            var p = ctx.Get<ShaderCompileParams>();
            var problems = UserShaders.Check(p.Kind, p.Glsl, p.Strict);
            return new { problem = problems.Count > 0 ? string.Join(" ", problems) : await RendererProcess.CompileAsync(new UserShader(UserShaders.Prefix + "check", p.Kind, string.Empty, p.Glsl), Path.Combine(_cacheDir, "shaders"), ctx.Cancellation).ConfigureAwait(false) };
        });
        rpc.Register("shaders.save", ctx =>
        {
            var p = ctx.Get<ShaderSaveParams>();
            try
            {
                return Task.FromResult<object?>(new { shader = UserShaders.Save(p.Kind, p.Label, p.Glsl, p.Strict) });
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
                throw RpcException.Say(-32602, "server.shader.tooBig");
            }

            var glsl = File.ReadAllText(p.Path);
            var kind = UserShaders.DetectKind(glsl) ?? throw RpcException.Say(-32602, "server.shader.noFunction");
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
