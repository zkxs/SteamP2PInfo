using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace SteamP2PInfo
{
    // credit to another https://github.com/tremwil project: https://github.com/tremwil/DS3ConnectionInfo/blob/24c71a6a4396d667565990030c5ee3b283c5788b/DS3ConnectionInfo/IpLocationAPI.cs
    static class IpLocationAPI
    {
        private static object lockObj;
        private static Timer queryTimer;
        private static Queue<string> ipQueue;
        private static Queue<Action<string>> actionQueue;

        static IpLocationAPI()
        {
            ipQueue = new Queue<string>();
            actionQueue = new Queue<Action<string>>();
            lockObj = new object();
            queryTimer = new Timer(QueryTask, null, 100, 2000); // To stay well below rate limit of 1 request every 1.25 seconds
        }

        private static string GetLocation(string ip)
        {
            Logger.WriteLine($"[IP LOOKUP] [{ip}]");
            string query = "http://ip-api.com/json/" + ip;
            WebRequest req = WebRequest.Create(query);
            HttpWebResponse resp;

            try
            {
                resp = (HttpWebResponse)req.GetResponse();
            }
            catch (WebException err)
            {
                return "WEB ERROR: " + err.Message;
            }

            if (resp.StatusCode == HttpStatusCode.OK)
            {
                using (StreamReader reader = new StreamReader(resp.GetResponseStream()))
                {
                    JObject data = JObject.Parse(reader.ReadToEnd());
                    if (data["status"].ToString() == "success")
                    {   // Issue #2 Fix: For city-states (e.g. Singapore), regionName is empty
                        return (data["regionName"].ToString() == "") ? data["country"].ToString() :
                            $"{data["regionName"]}, {data["country"]}";
                    }
                    return "GEOLOCATION FAIL: " + data["message"];
                }
            }

            return string.Format("HTTP ERROR ({0}): {1}", resp.StatusCode, resp.StatusDescription);
        }

        private static void QueryTask(object o)
        {
            if (ipQueue.Count != 0)
            {
                string ip;
                Action<string> cb;
                lock (lockObj)
                {
                    ip = ipQueue.Dequeue();
                    cb = actionQueue.Dequeue();
                }

                cb(GetLocation(ip));
            }
        }

        public static void GetLocationAsync(string ip, Action<string> callback)
        {
            lock (lockObj)
            {
                ipQueue.Enqueue(ip);
                actionQueue.Enqueue(callback);
            }
        }

        public static void GetBatchedLocationsAsync(List<(string ip, Action<string> callback)> batch)
        {
            lock (lockObj)
            {
                foreach (var query in batch)
                {
                    ipQueue.Enqueue(query.ip);
                    actionQueue.Enqueue(query.callback);
                }
            }
        }
    }
}
