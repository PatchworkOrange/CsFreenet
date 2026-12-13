// Port of freenet.clients.http.annotation.AllowData (a Java annotation): an attribute on a
// toadlet's HandleMethodXXX saying whether the request must (true) or may (false) carry data.
namespace Freenet.Clients.Http.Annotation;

[AttributeUsage(AttributeTargets.Method)]
public sealed class AllowDataAttribute : Attribute
{
    private readonly bool value;

    public AllowDataAttribute(bool value = false) => this.value = value;

    public bool Value() => value;
}
