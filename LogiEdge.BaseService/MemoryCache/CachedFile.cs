using System;
using System.Collections.Generic;
using System.Text;

namespace LogiEdge.BaseService.MemoryCache
{
    public class CachedFile
    {
        public required string MimeType { get; set; }
        public required byte[] Data { get; set; }
        /// <summary>
        /// If set to true, the file will be served at the endpoint "/tmp/{id:guid}" and can be accessed by its ID.
        /// Otherwise, it can only be accessed by the reference returned when it is cached.
        /// </summary>
        public required bool ServeAtEndpoint { get; set; }

        /// <summary>
        /// Optional download name. When set, the "/tmp/{id}/download" endpoint serves the file as an
        /// attachment under that name (the name always comes from the server, never from the request).
        /// </summary>
        public string? FileName { get; set; }
    }
}
