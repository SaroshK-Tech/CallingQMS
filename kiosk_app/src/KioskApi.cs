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
        public string QrPayload;
        public byte[] QrPng;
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
            : this(baseUrl, TimeSpan.FromSeconds(10))
        {
        }

        public KioskApi(string baseUrl, TimeSpan timeout)
        {
            BaseUrl = KioskConfig.NormalizeServerUrl(baseUrl);
            _client = new HttpClient();
            _client.Timeout = timeout;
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

        /// <summary>
        /// URL of a receipt QR. Built from the configured server URL instead of
        /// the reply's <c>qr_url</c>, so a proxy or <c>ALLOWED_HOSTS</c> rewrite
        /// (which can make the server report <c>localhost</c>) cannot send the
        /// kiosk to an unreachable host.
        /// </summary>
        public string TicketQrUrl(string ticketNumber)
        {
            return BaseUrl + "/api/ticket/" + Uri.EscapeDataString(ticketNumber) + "/qr.png";
        }

        /// <summary>
        /// QR PNG for an arbitrary 10-digit payload. Used only by test prints and
        /// <c>--diagnose</c> so the sample receipt shows the same QR block as a
        /// real ticket; returns null when the server is unreachable.
        /// </summary>
        public byte[] GetQrPng(string payload)
        {
            return DownloadImage(BaseUrl + "/api/qr/" + Uri.EscapeDataString(payload) + ".png");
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
                ticket.QrPayload = ToText(root, "qr_payload");
                if (string.IsNullOrEmpty(ticket.TicketNumber))
                {
                    throw new KioskApiException("The server did not return a ticket number.");
                }
                // The receipt QR is rendered server-side (the EXE has no QR
                // library).  A failed download must never block dispensing.
                ticket.QrPng = await DownloadImageAsync(TicketQrUrl(ticket.TicketNumber)).ConfigureAwait(false);
                if (ticket.QrPng == null)
                {
                    // Fall back to the reply's URL in case the server is mounted
                    // somewhere the configured base URL does not cover.
                    string serverQrUrl = ToText(root, "qr_url");
                    if (!string.IsNullOrEmpty(serverQrUrl) &&
                        !string.Equals(serverQrUrl, TicketQrUrl(ticket.TicketNumber), StringComparison.OrdinalIgnoreCase))
                    {
                        ticket.QrPng = await DownloadImageAsync(serverQrUrl).ConfigureAwait(false);
                    }
                }
                return ticket;
            }
        }

        private byte[] DownloadImage(string url)
        {
            try
            {
                return DownloadImageAsync(url).GetAwaiter().GetResult();
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Downloads an image and rejects anything that is not a real PNG/JPEG.
        /// Error pages (404 HTML from an old server) are 200-or-not and would
        /// otherwise be handed to GDI+ as a "QR image".
        /// </summary>
        private async Task<byte[]> DownloadImageAsync(string url)
        {
            try
            {
                using (HttpResponseMessage response = await _client.GetAsync(url).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        return null;
                    }
                    byte[] data = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    return LooksLikeImage(data) ? data : null;
                }
            }
            catch
            {
                return null;
            }
        }

        private static bool LooksLikeImage(byte[] data)
        {
            if (data == null || data.Length < 8)
            {
                return false;
            }
            // PNG
            if (data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47)
            {
                return true;
            }
            // JPEG
            return data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF;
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
