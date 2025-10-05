using EdiFabric.Core.Model.Edi;
using EdiFabric.Core.Model.Edi.Edifact;
using EdiFabric.Examples.EDIFACT.Common;
using EdiFabric.Framework.Readers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System.Xml.Linq;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.MapPost("/edifact-to-xml", async ([FromForm] IFormFile file) =>
{
    if (file == null || file.Length == 0)
        return Results.BadRequest("No file uploaded");

    // If running with a trial, ensure the SerialKey is set before parsing

    using var ms = new MemoryStream();
    await file.CopyToAsync(ms);
    ms.Position = 0;

    List<IEdiItem> ediItems;
    using (var ediReader = new EdifactReader(ms, "EdiFabric.Templates.Edifact"))
    {
        ediItems = ediReader.ReadToEnd().ToList();
    }

    var unb = ediItems.OfType<UNB>().SingleOrDefault();
    var ung = ediItems.OfType<UNG>().SingleOrDefault();

    var messages = ediItems.OfType<EdiMessage>().ToList();

    var root = new XElement("EdifactDocument");

    if (unb != null)
    {
        var interchange = new XElement("Interchange",
            new XElement("Sender", unb.INTERCHANGESENDER_2?.InterchangeSenderIdentification_1),
            new XElement("Receiver", unb.INTERCHANGERECIPIENT_3?.InterchangeRecipientIdentification_1),
            new XElement("ControlRef", unb.InterchangeControlReference_5),
            new XElement("Date", unb.DATEANDTIMEOFPREPARATION_4?.Date_1),
            new XElement("Time", unb.DATEANDTIMEOFPREPARATION_4?.Time_2)
        );
        root.Add(interchange);
    }

    if (ung != null)
    {
        var group = new XElement("Group",
            new XElement("GroupRef", ung.GroupReferenceNumber_5),
            new XElement("ControllingAgency", ung.ControllingAgency_6)
        );
        root.Add(group);
    }

    foreach (var message in messages)
    {
        XDocument xml = message.Serialize(); // uses XmlSerializer

        var business = new XElement("BusinessContext");
        var messageName = message.GetType().Name; // e.g., TSORDERS, TSINVOIC
        business.Add(new XElement("MessageType", messageName));

        // Try to capture common business keys when available
        var bgmProp = message.GetType().GetProperty("BGM");
        if (bgmProp != null)
        {
            var bgm = bgmProp.GetValue(message);
            if (bgm != null)
            {
                var dmNumberProp = bgm.GetType().GetProperty("Documentmessagenumber_02")
                                   ?? bgm.GetType().GetProperty("C106_02")?.PropertyType.GetProperty("DocumentIdentifier_01");
                string? docNumber = null;
                try
                {
                    // D96A: BGM.Documentmessagenumber_02; PADIS/others might use C106
                    docNumber = (string?)bgm.GetType().GetProperty("Documentmessagenumber_02")?.GetValue(bgm);
                    if (docNumber == null)
                    {
                        var c106 = bgm.GetType().GetProperty("DOCUMENTMESSAGEIDENTIFICATION_02")?.GetValue(bgm)
                                   ?? bgm.GetType().GetProperty("C106_02")?.GetValue(bgm);
                        if (c106 != null)
                        {
                            docNumber = (string?)c106.GetType().GetProperty("Documentidentifier_01")?.GetValue(c106)
                                     ?? (string?)c106.GetType().GetProperty("DocumentIdentifier_01")?.GetValue(c106);
                        }
                    }
                }
                catch { }

                if (!string.IsNullOrEmpty(docNumber))
                    business.Add(new XElement("DocumentNumber", docNumber));
            }
        }

        var wrapped = new XElement("Message",
            new XElement("Xml", xml.Root),
            business
        );
        root.Add(wrapped);
    }

    var output = new XDocument(root);
    return Results.Content(output.ToString(SaveOptions.DisableFormatting), "application/xml");
})
.Produces(StatusCodes.Status200OK, contentType: "application/xml")
.Produces(StatusCodes.Status400BadRequest)
.Accepts<IFormFile>("multipart/form-data");

app.Run();
