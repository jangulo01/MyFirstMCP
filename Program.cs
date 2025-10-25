using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Net.Http.Json;
using System.Text.Json;
using MailKit.Net.Imap;
using MailKit.Search;
using MailKit;
using MimeKit;

var builder = Host.CreateApplicationBuilder(args);

// Configurar los logs para que vayan a stderr
builder.Logging.AddConsole(consoleLogOptions =>
{
    consoleLogOptions.LogToStandardErrorThreshold = LogLevel.Trace;
});

// Registrar HttpClient para llamadas a la API de Claude
builder.Services.AddHttpClient();

// Configurar el servidor MCP
builder.Services
    .AddMcpServer()
    .WithStdioServerTransport()
    .WithToolsFromAssembly();

await builder.Build().RunAsync();

// ==================== HERRAMIENTAS ORIGINALES ====================
[McpServerToolType]
public static class EchoTool
{
    [McpServerTool, Description("Devuelve el mensaje enviado por el cliente.")]
    public static string Echo(string message)
        => $"Hola desde C#: {message}";

    [McpServerTool, Description("Devuelve el mensaje en reversa.")]
    public static string ReverseEcho(string message)
        => new string(message.Reverse().ToArray());
}

// ==================== HERRAMIENTAS DE EMAIL ====================
[McpServerToolType]
public static class EmailTools
{
    [McpServerTool, Description("Lee los últimos correos electrónicos de una cuenta de Gmail/IMAP. Parámetros: servidorImap (ej: imap.gmail.com), puerto (ej: 993), email, password (contraseña de aplicación), cantidad (número de correos a leer, default: 5).")]
    public static async Task<string> LeerCorreos(
        string servidorImap,
        int puerto,
        string email,
        string password,
        int cantidad = 5)
    {
        try
        {
            using var client = new ImapClient();

            // Conectar al servidor IMAP con SSL
            await client.ConnectAsync(servidorImap, puerto, MailKit.Security.SecureSocketOptions.SslOnConnect);

            // Autenticar
            await client.AuthenticateAsync(email, password);

            // Abrir la carpeta INBOX
            var inbox = client.Inbox;
            await inbox.OpenAsync(FolderAccess.ReadOnly);

            var totalMensajes = inbox.Count;
            if (totalMensajes == 0)
            {
                await client.DisconnectAsync(true);
                return "No hay correos en la bandeja de entrada.";
            }

            var correos = new List<string>();

            // Calcular el rango de mensajes a obtener (los más recientes)
            var inicio = Math.Max(0, totalMensajes - cantidad);
            var fin = totalMensajes - 1;

            // Obtener los mensajes más recientes
            for (int i = fin; i >= inicio; i--)
            {
                var mensaje = await inbox.GetMessageAsync(i);

                var correoInfo = $@"
==========================================
📧 CORREO #{fin - i + 1}
==========================================
De: {mensaje.From}
Para: {mensaje.To}
Asunto: {mensaje.Subject}
Fecha: {mensaje.Date}
------------------------------------------
{mensaje.TextBody ?? mensaje.HtmlBody ?? "[Sin contenido de texto]"}
==========================================
";
                correos.Add(correoInfo);
            }

            await client.DisconnectAsync(true);

            return $"Total de correos encontrados: {totalMensajes}\nMostrando los últimos {correos.Count} correos:\n\n" + string.Join("\n\n", correos);
        }
        catch (Exception ex)
        {
            return $"❌ Error al leer correos: {ex.Message}\n\nPosibles causas:\n- Contraseña incorrecta (usa contraseña de aplicación de Gmail)\n- Servidor IMAP o puerto incorrectos\n- Conexión a internet\n- IMAP no habilitado en tu cuenta";
        }
    }

    [McpServerTool, Description("Lee correos no leídos de una cuenta de Gmail/IMAP. Parámetros: servidorImap, puerto, email, password.")]
    public static async Task<string> LeerCorreosNoLeidos(
        string servidorImap,
        int puerto,
        string email,
        string password)
    {
        try
        {
            using var client = new ImapClient();

            await client.ConnectAsync(servidorImap, puerto, MailKit.Security.SecureSocketOptions.SslOnConnect);
            await client.AuthenticateAsync(email, password);

            var inbox = client.Inbox;
            await inbox.OpenAsync(FolderAccess.ReadOnly);

            // Buscar solo correos no leídos
            var uidsNoLeidos = inbox.Search(SearchQuery.NotSeen).ToList();

            if (uidsNoLeidos.Count == 0)
            {
                await client.DisconnectAsync(true);
                return "✅ No hay correos sin leer. ¡Bandeja de entrada limpia!";
            }

            var correos = new List<string>();

            foreach (var uid in uidsNoLeidos)
            {
                var mensaje = await inbox.GetMessageAsync(uid);

                var correoInfo = $@"
==========================================
📬 CORREO NO LEÍDO
==========================================
De: {mensaje.From}
Para: {mensaje.To}
Asunto: {mensaje.Subject}
Fecha: {mensaje.Date}
------------------------------------------
{mensaje.TextBody ?? mensaje.HtmlBody ?? "[Sin contenido de texto]"}
==========================================
";
                correos.Add(correoInfo);
            }

            await client.DisconnectAsync(true);

            return $"📬 Correos sin leer: {uidsNoLeidos.Count}\n\n" + string.Join("\n\n", correos);
        }
        catch (Exception ex)
        {
            return $"❌ Error al leer correos no leídos: {ex.Message}";
        }
    }

    [McpServerTool, Description("Busca correos por remitente. Parámetros: servidorImap, puerto, email, password, remitente (email del remitente a buscar).")]
    public static async Task<string> BuscarCorreosPorRemitente(
        string servidorImap,
        int puerto,
        string email,
        string password,
        string remitente)
    {
        try
        {
            using var client = new ImapClient();

            await client.ConnectAsync(servidorImap, puerto, MailKit.Security.SecureSocketOptions.SslOnConnect);
            await client.AuthenticateAsync(email, password);

            var inbox = client.Inbox;
            await inbox.OpenAsync(FolderAccess.ReadOnly);

            // Buscar correos del remitente especificado
            var uids = inbox.Search(SearchQuery.FromContains(remitente)).ToList();

            if (uids.Count == 0)
            {
                await client.DisconnectAsync(true);
                return $"No se encontraron correos de: {remitente}";
            }

            var correos = new List<string>();

            foreach (var uid in uids.Take(10)) // Limitar a 10 correos
            {
                var mensaje = await inbox.GetMessageAsync(uid);

                var correoInfo = $@"
==========================================
De: {mensaje.From}
Asunto: {mensaje.Subject}
Fecha: {mensaje.Date}
------------------------------------------
{(mensaje.TextBody ?? mensaje.HtmlBody ?? "[Sin contenido]").Substring(0, Math.Min(200, (mensaje.TextBody ?? mensaje.HtmlBody ?? "").Length))}...
==========================================
";
                correos.Add(correoInfo);
            }

            await client.DisconnectAsync(true);

            return $"🔍 Encontrados {uids.Count} correos de '{remitente}' (mostrando primeros 10):\n\n" + string.Join("\n\n", correos);
        }
        catch (Exception ex)
        {
            return $"❌ Error al buscar correos: {ex.Message}";
        }
    }
}

// ==================== HERRAMIENTAS DE CLAUDE API ====================
[McpServerToolType]
public static class ClaudeTools
{
    private static readonly HttpClient _httpClient = new HttpClient();

    [McpServerTool, Description("Envía un mensaje a Claude API y obtiene una respuesta. Parámetros: apiKey (tu clave de API de Anthropic), mensaje (tu pregunta o instrucción).")]
    public static async Task<string> PreguntarAClaude(string apiKey, string mensaje)
    {
        try
        {
            var requestBody = new
            {
                model = "claude-sonnet-4-20250514",
                max_tokens = 4096,
                messages = new[]
                {
                    new { role = "user", content = mensaje }
                }
            };

            var request = new HttpRequestMessage(HttpMethod.Post, "https://api.anthropic.com/v1/messages")
            {
                Content = JsonContent.Create(requestBody)
            };

            request.Headers.Add("x-api-key", apiKey);
            request.Headers.Add("anthropic-version", "2023-06-01");

            var response = await _httpClient.SendAsync(request);
            var responseContent = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                return $"❌ Error en la API de Claude ({response.StatusCode}):\n{responseContent}\n\nVerifica tu API key en: https://console.anthropic.com/";
            }

            var jsonResponse = JsonDocument.Parse(responseContent);
            var content = jsonResponse.RootElement
                .GetProperty("content")[0]
                .GetProperty("text")
                .GetString();

            return $"🤖 Claude responde:\n\n{content}";
        }
        catch (Exception ex)
        {
            return $"❌ Error al contactar a Claude: {ex.Message}";
        }
    }

    [McpServerTool, Description("Lee correos y pide a Claude que los resuma. Parámetros: apiKey, servidorImap, puerto, email, password, cantidad (default: 5).")]
    public static async Task<string> ResumirCorreosConClaude(
        string apiKey,
        string servidorImap,
        int puerto,
        string email,
        string password,
        int cantidad = 5)
    {
        // Primero, obtener los correos
        var correos = await EmailTools.LeerCorreos(servidorImap, puerto, email, password, cantidad);

        if (correos.StartsWith("❌") || correos.Contains("No hay correos"))
        {
            return correos;
        }

        // Luego, pedirle a Claude que los resuma
        var prompt = $@"Eres un asistente de gestión de correos electrónicos. Analiza los siguientes correos y genera un resumen ejecutivo.

Para cada correo, proporciona:
1. 👤 Remitente
2. 📋 Asunto
3. 📝 Resumen breve (máximo 2 líneas)
4. ⚡ Nivel de urgencia: 🔴 URGENTE | 🟡 IMPORTANTE | 🟢 NORMAL | ⚪ BAJA

Al final, proporciona:
- ✅ Acciones recomendadas (si hay correos que requieren respuesta)
- 📊 Resumen general (1-2 líneas sobre el estado general de la bandeja)

Correos a analizar:

{correos}";

        var resumen = await PreguntarAClaude(apiKey, prompt);

        return $"📧 RESUMEN DE CORREOS GENERADO POR CLAUDE\n{new string('=', 50)}\n\n{resumen}";
    }

    [McpServerTool, Description("Lee correos no leídos y pide a Claude que identifique los más importantes y urgentes. Parámetros: apiKey, servidorImap, puerto, email, password.")]
    public static async Task<string> IdentificarCorreosImportantesConClaude(
        string apiKey,
        string servidorImap,
        int puerto,
        string email,
        string password)
    {
        // Obtener correos no leídos
        var correos = await EmailTools.LeerCorreosNoLeidos(servidorImap, puerto, email, password);

        if (correos.StartsWith("❌") || correos.Contains("No hay correos sin leer"))
        {
            return correos;
        }

        // Pedirle a Claude que identifique los importantes
        var prompt = $@"Eres un asistente experto en priorización de correos electrónicos. Analiza estos correos NO LEÍDOS y clasifícalos.

Crea una clasificación clara con estas categorías:

🔴 URGENTE (Requieren acción INMEDIATA hoy)
- Lista los correos con: Remitente, Asunto, Razón de urgencia, Acción sugerida

🟡 IMPORTANTE (Atender en 24-48 horas)
- Lista los correos con: Remitente, Asunto, Por qué es importante

🟢 NORMAL (Pueden esperar esta semana)
- Lista los correos brevemente

⚪ BAJA PRIORIDAD (Informativos, newsletters, etc.)
- Solo cuenta cuántos hay

Al final proporciona:
📋 PLAN DE ACCIÓN: Los 3 correos más críticos que debes atender primero

Correos a analizar:

{correos}";

        var analisis = await PreguntarAClaude(apiKey, prompt);

        return $"🎯 ANÁLISIS DE PRIORIDAD DE CORREOS\n{new string('=', 50)}\n\n{analisis}";
    }

    [McpServerTool, Description("Analiza correos y genera respuestas sugeridas para los más importantes. Parámetros: apiKey, servidorImap, puerto, email, password, cantidad (default: 3).")]
    public static async Task<string> GenerarRespuestasSugeridas(
        string apiKey,
        string servidorImap,
        int puerto,
        string email,
        string password,
        int cantidad = 3)
    {
        // Obtener correos no leídos
        var correos = await EmailTools.LeerCorreosNoLeidos(servidorImap, puerto, email, password);

        if (correos.StartsWith("❌") || correos.Contains("No hay correos sin leer"))
        {
            return correos;
        }

        var prompt = $@"Eres un asistente de redacción de correos profesional. Analiza estos correos no leídos y genera respuestas sugeridas para los {cantidad} más importantes.

Para cada correo que requiera respuesta, proporciona:
1. 📧 CORREO ORIGINAL (Remitente + Asunto)
2. 💡 CONTEXTO: Por qué necesita respuesta
3. ✍️ RESPUESTA SUGERIDA: Un borrador profesional, cortés y conciso
4. 🎯 TONO: [Formal/Semiformal/Amigable]

Enfócate en correos que:
- Hagan preguntas directas
- Requieran confirmación
- Sean de clientes/jefes/personas importantes
- Tengan deadlines o solicitudes específicas

Correos:

{correos}";

        var respuestas = await PreguntarAClaude(apiKey, prompt);

        return $"✍️ RESPUESTAS SUGERIDAS POR CLAUDE\n{new string('=', 50)}\n\n{respuestas}";
    }
}

// ==================== HERRAMIENTAS DE UTILIDAD ====================
[McpServerToolType]
public static class UtilityTools
{
    [McpServerTool, Description("Obtiene la fecha y hora actual del servidor.")]
    public static string ObtenerFechaHora()
    {
        var ahora = DateTime.Now;
        return $"📅 Fecha: {ahora:dddd, dd MMMM yyyy}\n🕐 Hora: {ahora:HH:mm:ss}\n🌍 Zona horaria: {TimeZoneInfo.Local.DisplayName}";
    }

    [McpServerTool, Description("Cuenta palabras y caracteres en un texto.")]
    public static string ContarTexto(string texto)
    {
        var palabras = texto.Split(new[] { ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries).Length;
        var caracteres = texto.Length;
        var caracteresNoEspacios = texto.Replace(" ", "").Replace("\n", "").Replace("\r", "").Replace("\t", "").Length;
        var lineas = texto.Split('\n').Length;

        return $@"📊 Análisis de texto:
- Palabras: {palabras}
- Caracteres (con espacios): {caracteres}
- Caracteres (sin espacios): {caracteresNoEspacios}
- Líneas: {lineas}
- Promedio palabras/línea: {(lineas > 0 ? palabras / lineas : 0)}";
    }
}
