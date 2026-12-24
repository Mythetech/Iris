using System;
using Iris.Contracts.Templates.Models;

namespace Iris.Components.Templates
{
    public interface ITemplateService
    {
        public Task<List<Template>> GetTemplatesAsync();

        /// <summary>Stores a new template and returns the stored copy, which carries the id it was given.</summary>
        public Task<Template> CreateTemplateAsync(Template template);

        public Task UpdateTemplateAsync(Template template);

        public Task DeleteTemplateAsync(Template template);
    }
}

