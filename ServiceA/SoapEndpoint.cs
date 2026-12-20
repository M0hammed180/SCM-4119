using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace ServiceA;

public static class SoapEndpoint
{
    private const string Ns = "http://scm4119.example.com/rental";
    private static readonly XNamespace Env = "http://schemas.xmlsoap.org/soap/envelope/";
    private static readonly XNamespace Tns = Ns;

    public static void MapSoap(this WebApplication app)
    {
        app.MapGet("/soap", () => Results.Content(Wsdl, "text/xml"));

        app.MapPost("/soap", async (HttpContext ctx, RentalService svc) =>
        {
            try
            {
                var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, Async = true };
                using var reader = XmlReader.Create(ctx.Request.Body, settings);
                var doc = await XDocument.LoadAsync(reader, LoadOptions.None, CancellationToken.None);
                var op = doc.Root?.Element(Env + "Body")?.Elements().FirstOrDefault();
                if (op == null || op.Name != Tns + "GetAvailability")
                {
                    await Fault(ctx, "Client", "unknown operation");
                    return Results.Empty;
                }
                var rid = op.Element(Tns + "resourceId")?.Value;
                if (string.IsNullOrWhiteSpace(rid))
                {
                    await Fault(ctx, "Client", "resourceId is required");
                    return Results.Empty;
                }
                var a = await svc.GetAvailabilityAsync(rid.Trim());
                var response = Envelope(new XElement(Tns + "GetAvailabilityResponse",
                    new XAttribute(XNamespace.Xmlns + "r", Ns),
                    new XElement(Tns + "resourceId", a.ResourceId),
                    new XElement(Tns + "capacity", a.Capacity),
                    new XElement(Tns + "available", a.Available)));
                await Send(ctx, 200, response);
            }
            catch (XmlException) { await Fault(ctx, "Client", "malformed XML"); }
            catch (RuleException ex) { await Fault(ctx, ex.Status >= 500 ? "Server" : "Client", ex.Message); }
            return Results.Empty;
        });
    }

    private static XDocument Envelope(XElement content) =>
        new(new XElement(Env + "Envelope",
            new XAttribute(XNamespace.Xmlns + "soapenv", Env.NamespaceName),
            new XElement(Env + "Body", content)));

    private static Task Fault(HttpContext ctx, string code, string message) =>
        Send(ctx, 500, Envelope(new XElement(Env + "Fault",
            new XElement("faultcode", "soapenv:" + code),
            new XElement("faultstring", message))));

    private static async Task Send(HttpContext ctx, int status, XDocument doc)
    {
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "text/xml; charset=utf-8";
        await ctx.Response.WriteAsync("<?xml version=\"1.0\" encoding=\"utf-8\"?>" + doc.ToString(SaveOptions.DisableFormatting));
    }

    private const string Wsdl = """
<?xml version="1.0" encoding="utf-8"?>
<wsdl:definitions name="RentalService"
  targetNamespace="http://scm4119.example.com/rental"
  xmlns:wsdl="http://schemas.xmlsoap.org/wsdl/"
  xmlns:soap="http://schemas.xmlsoap.org/wsdl/soap/"
  xmlns:xsd="http://www.w3.org/2001/XMLSchema"
  xmlns:tns="http://scm4119.example.com/rental">
  <wsdl:types>
    <xsd:schema targetNamespace="http://scm4119.example.com/rental" elementFormDefault="qualified">
      <xsd:element name="GetAvailability">
        <xsd:complexType><xsd:sequence>
          <xsd:element name="resourceId" type="xsd:string"/>
        </xsd:sequence></xsd:complexType>
      </xsd:element>
      <xsd:element name="GetAvailabilityResponse">
        <xsd:complexType><xsd:sequence>
          <xsd:element name="resourceId" type="xsd:string"/>
          <xsd:element name="capacity" type="xsd:int"/>
          <xsd:element name="available" type="xsd:int"/>
        </xsd:sequence></xsd:complexType>
      </xsd:element>
    </xsd:schema>
  </wsdl:types>
  <wsdl:message name="GetAvailabilityIn"><wsdl:part name="parameters" element="tns:GetAvailability"/></wsdl:message>
  <wsdl:message name="GetAvailabilityOut"><wsdl:part name="parameters" element="tns:GetAvailabilityResponse"/></wsdl:message>
  <wsdl:portType name="RentalPortType">
    <wsdl:operation name="GetAvailability">
      <wsdl:input message="tns:GetAvailabilityIn"/>
      <wsdl:output message="tns:GetAvailabilityOut"/>
    </wsdl:operation>
  </wsdl:portType>
  <wsdl:binding name="RentalBinding" type="tns:RentalPortType">
    <soap:binding style="document" transport="http://schemas.xmlsoap.org/soap/http"/>
    <wsdl:operation name="GetAvailability">
      <soap:operation soapAction="http://scm4119.example.com/rental/GetAvailability"/>
      <wsdl:input><soap:body use="literal"/></wsdl:input>
      <wsdl:output><soap:body use="literal"/></wsdl:output>
    </wsdl:operation>
  </wsdl:binding>
  <wsdl:service name="RentalService">
    <wsdl:port name="RentalPort" binding="tns:RentalBinding">
      <soap:address location="http://localhost:5001/soap"/>
    </wsdl:port>
  </wsdl:service>
</wsdl:definitions>
""";
}
