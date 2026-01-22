using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ConsoleApp6;
class Program
{
    // Спільний чат-лог
    static readonly List<string> ChatLog = new();
    static readonly object ChatLock = new();

    // Для кожного клієнта: з якого індексу він вже “бачив” повідомлення
    static readonly Dictionary<int, int> LastReadIndex = new();
    static int NextClientId = 1;

    static async Task Main()
    {
        int port = 5001;
        var listener = new TcpListener(IPAddress.Any, port);
        listener.Start();
        Console.WriteLine($"Chat server started on port {port}");

        while (true)
        {
            var tcp = await listener.AcceptTcpClientAsync();
            int clientId = Interlocked.Increment(ref NextClientId);
            lock (ChatLock) LastReadIndex[clientId] = 0;

            _ = Task.Run(() => HandleClientAsync(tcp, clientId));
        }
    }

    static async Task HandleClientAsync(TcpClient tcp, int clientId)
    {
        string username = $"User{clientId}";

        try
        {
            using (tcp)
            using (var stream = tcp.GetStream())
            using (var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true))
            using (var writer = new StreamWriter(stream, Encoding.UTF8, leaveOpen: true) { AutoFlush = true })
            {
                // 1) Чекаємо USER|...
                string? hello = await reader.ReadLineAsync();
                if (hello == null || !hello.StartsWith("USER|"))
                {
                    await writer.WriteLineAsync("ERROR: first command must be USER|username");
                    return;
                }

                username = hello.Substring("USER|".Length).Trim();
                if (string.IsNullOrWhiteSpace(username)) username = $"User{clientId}";

                AddMessage($"[SERVER]: {username} joined");

                // 2) Команди
                while (true)
                {
                    string? line = await reader.ReadLineAsync();
                    if (line == null) break;

                    if (line.StartsWith("SEND|"))
                    {
                        string msg = line.Substring("SEND|".Length);
                        msg = msg.Replace("\r", " ").Replace("\n", " ").Trim();
                        if (msg.Length > 0)
                            AddMessage($"[{username}]: {msg}");
                    }
                    else if (line == "PULL")
                    {
                        // Віддати тільки нові повідомлення
                        List<string> toSend;
                        lock (ChatLock)
                        {
                            int last = LastReadIndex[clientId];
                            int total = ChatLog.Count;
                            toSend = (last < total) ? ChatLog.GetRange(last, total - last) : new List<string>();
                            LastReadIndex[clientId] = total;
                        }

                        foreach (var m in toSend)
                            await writer.WriteLineAsync(m);

                        await writer.WriteLineAsync("END");
                    }
                    else if (line == "QUIT")
                    {
                        break;
                    }
                    else
                    {
                        await writer.WriteLineAsync("ERROR: unknown command");
                    }
                }
            }
        }
        catch
        {
            // ігноруємо, клієнт міг “відвалитися”
        }
        finally
        {
            lock (ChatLock)
            {
                LastReadIndex.Remove(clientId);
            }
            AddMessage($"[SERVER]: {username} left");
        }
    }

    static void AddMessage(string message)
    {
        lock (ChatLock)
        {
            ChatLog.Add(message);
            // (За бажанням) обмежити лог, щоб не ріс безкінечно:
            // if (ChatLog.Count > 1000) ChatLog.RemoveRange(0, 200);
        }
        Console.WriteLine(message);
    }
}
