using System;
using System.Text.Json;

namespace Iris.Contracts.Templates.Models
{
    public class Template
    {
        public Guid TemplateId { get; init; }

        public string Name { get; set; } = "";

        private string _json =
        @"{

        }";

        public string Json
        {
            get => _json;
            set
            {
                _json = value;
                _formattedJson = null;
            }
        }

        public int Version { get; set; }

        private string? _formattedJson;
        private readonly JsonSerializerOptions _options = new() { WriteIndented = true };

        public string FormattedJson
        {
            get
            {
                if (_formattedJson == null)
                {
                    try
                    {
                        var jsonDocument = JsonDocument.Parse(Json);
                        _formattedJson = JsonSerializer.Serialize(jsonDocument.RootElement, _options);
                    }
                    catch (JsonException)
                    {
                        _formattedJson = Json;
                    }
                }

                return _formattedJson;
            }
        }
    }
}

