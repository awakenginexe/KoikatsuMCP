using System;
using System.Collections.Generic;

namespace KoikatuMakerMCP.Core
{
    /// <summary>Stable machine-readable error codes returned to the MCP server.</summary>
    public static class ErrorCodes
    {
        public const string BadArgs = "BAD_ARGS";
        public const string UnknownCommand = "UNKNOWN_COMMAND";
        public const string NotInMaker = "NOT_IN_MAKER";
        public const string NotReady = "NOT_READY";
        public const string Timeout = "TIMEOUT";
        public const string Canceled = "CANCELED";
        public const string Busy = "BUSY";
        public const string Internal = "INTERNAL";
        public const string ForbiddenPath = "FORBIDDEN_PATH";
        public const string NotFound = "NOT_FOUND";
        public const string Exists = "ALREADY_EXISTS";
        public const string Unsupported = "UNSUPPORTED";
        public const string Conflict = "CONFLICT";
        public const string Failed = "FAILED";
    }

    /// <summary>Thrown by command handlers to produce a structured, actionable error.</summary>
    public sealed class CommandException : Exception
    {
        public readonly string Code;
        public readonly string Hint;
        public readonly object Payload;

        public CommandException(string code, string message, string hint = null, object payload = null)
            : base(message)
        {
            Code = code;
            Hint = hint;
            Payload = payload;
        }
    }

    /// <summary>NDJSON wire format: one JSON object per line, field "t" = message type.</summary>
    public static class Wire
    {
        public const int ProtocolVersion = 1;

        public static string Ok(object id, object result)
        {
            var m = new Dictionary<string, object>();
            m["t"] = "res";
            m["id"] = id;
            m["ok"] = true;
            m["result"] = result;
            return Json.Serialize(m);
        }

        public static string Err(object id, string code, string message, string hint, object data)
        {
            var e = new Dictionary<string, object>();
            e["code"] = code;
            e["message"] = message;
            if (hint != null) e["hint"] = hint;
            if (data != null) e["data"] = data;
            var m = new Dictionary<string, object>();
            m["t"] = "res";
            m["id"] = id;
            m["ok"] = false;
            m["error"] = e;
            return Json.Serialize(m);
        }

        public static string Event(string name, object data)
        {
            var m = new Dictionary<string, object>();
            m["t"] = "evt";
            m["name"] = name;
            m["data"] = data;
            return Json.Serialize(m);
        }

        public static string Fatal(string code, string message)
        {
            var m = new Dictionary<string, object>();
            m["t"] = "err";
            m["code"] = code;
            m["message"] = message;
            return Json.Serialize(m);
        }
    }
}
