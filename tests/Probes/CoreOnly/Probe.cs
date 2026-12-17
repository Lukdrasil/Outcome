// Inside the namespace of HttpContext, so the name needs no using: the only way this fails is that ASP.NET Core is not referenced.
namespace Microsoft.AspNetCore.Http;

public static class Probe
{
    public static Lukdrasil.Outcome.Result Answer(HttpContext context) => Lukdrasil.Outcome.Result.Success();
}
