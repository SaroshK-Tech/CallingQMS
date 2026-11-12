using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace EqmsKiosk
{
    internal sealed class ServiceDto
    {
        public int Id;
        public string Name;
        /// <summary>Text shown on the kiosk button (category name, never the prefix).</summary>
        public string Label;
        public string Prefix;
    }

    internal sealed class TicketDto
    {
        public string TicketNumber;
        public string ServiceName;
        public string CreatedAt;
        public string FeedbackUrl;
    }

    internal sealed class KioskApiException : Exception
    {
        public KioskApiException(string message) : base(message)
        {
        }
    }

    /// <summary>Thin JSON client for the Django kiosk endpoints.</summary>
    internal sealed class KioskApi : IDisposable
    {
        private readonly HttpClient _client;
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();

        public string BaseUrl { get; private set; }

        public KioskApi(string baseUrl)
        {
            BaseUrl = KioskConfig.NormalizeServerUrl(baseUrl);
            _client = new HttpClient();
            _client.Timeout = TimeSpan.FromSeconds(10);
            _client.DefaultRequestHeaders.Add("User-Agent", "EQMS-Kiosk-App/1.0");
        }

        public async Task<List<ServiceDto>> GetServicesAsync()
        {
            string body = await _client.GetStringAsync(BaseUrl + "/api/services/").ConfigureAwait(false);
            Dictionary<string, object> root = _json.DeserializeObject(body) as Dictionary<string, object>;
            if (root == null)
            {
                throw new KioskApiException("The server sent an unexpected reply.");
            }

            List<ServiceDto> services = new List<ServiceDto>();
            object rawServices;
            if (root.TryGetValue("services", out rawServices))
            {
                object[] items = rawServices as object[];
                if (items != null)
                {
                    foreach (object item in items)
                    {
                        Dictionary<string, object> row = item as Dictionary<string, object>;
                        if (row == null)
                        {
                            continue;
                        }
                        ServiceDto service = new ServiceDto();
                        service.Id = ToInt(row, "id");
                        service.Name = ToText(row, "name");
                        service.Label = ToText(row, "label");
                        service.Prefix = ToText(row, "prefix");
                        if (string.IsNullOrEmpty(service.Label))
                        {
                            service.Label = service.Name;
                        }
                        if (service.Id > 0)
                        {
                            services.Add(service);
                        }
                    }
                }
            }
            return services;
        }

        public async Task<TicketDto> CreateTicketAsync(int serviceId)
        {
            string payload = "{\"service_id\":" + serviceId.ToString(CultureInfo.InvariantCulture) + "}";
            using (StringContent content = new StringContent(payload, Encoding.UTF8, "application/json"))
            using (HttpResponseMessage response = await _client.PostAsync(BaseUrl + "/api/generate/", content).ConfigureAwait(false))
            {
                string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                Dictionary<string, object> root = _json.DeserializeObject(body) as Dictionary<string, object>;
                if (!response.IsSuccessStatusCode)
                {
                    string message = root != null ? ToText(root, "error") : "";
                    if (string.IsNullOrEmpty(message))
                    {
                        message = "Ticket request failed (" + ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture) + ").";
                    }
                    throw new KioskApiException(message);
                }
                if (root == null)
                {
                    throw new KioskApiException("The server sent an unexpected ticket reply.");
                }

                TicketDto ticket = new TicketDto();
                ticket.TicketNumber = ToText(root, "ticket_number");
                ticket.ServiceName = ToText(root, "service");
                ticket.CreatedAt = ToText(root, "created_at");
                ticket.FeedbackUrl = ToText(root, "feedback_url");
                if (string.IsNullOrEmpty(ticket.TicketNumber))
                {
                    throw new KioskApiException("The server did not return a ticket number.");
                }
                return ticket;
            }
        }

        private static string ToText(Dictionary<string, object> row, string key)
        {
            object value;
            if (!row.TryGetValue(key, out value) || value == null)
            {
                return "";
            }
            return Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        private static int ToInt(Dictionary<string, object> row, string key)
        {
            int parsed;
            if (int.TryParse(ToText(row, key), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
            {
                return parsed;
            }
            return 0;
        }

        public void Dispose()
        {
            _client.Dispose();
        }
    }
}
