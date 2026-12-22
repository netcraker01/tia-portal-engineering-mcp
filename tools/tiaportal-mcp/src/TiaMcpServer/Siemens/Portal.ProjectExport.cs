using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpServer.Siemens
{
    public partial class Portal
    {
        /// <summary>
        /// Enumerates PLC tag tables recursively and returns slash-separated group paths.
        /// Every Openness object is inspected inside the Portal STA; only strings cross the boundary.
        /// </summary>
        public List<string> GetPlcTagTablePaths(string softwarePath)
        {
            return _sta.Run(() =>
            {
                if (IsProjectNull())
                    throw new PortalException(PortalErrorCode.InvalidState, "No project is open.");
                var plc = GetPlcSoftware(softwarePath);
                if (plc == null)
                    throw new PortalException(PortalErrorCode.NotFound, "PLC software not found at '" + softwarePath + "'.");

                var root = TryGetPropertyValue(plc, "TagTableGroup");
                if (root == null)
                    throw new PortalException(PortalErrorCode.NotFound, "PLC TagTableGroup is not exposed by this Openness object.");

                var result = new List<string>();
                CollectTagTablePaths(root, "", result, new HashSet<object>(), true);
                return result;
            });
        }

        /// <summary>Exports a tag table resolved by full group path, avoiding ambiguity between equal names.</summary>
        public bool ExportPlcTagTableByPath(string softwarePath, string tablePath, string exportPath)
        {
            return _sta.Run(() =>
            {
                if (IsProjectNull())
                    throw new PortalException(PortalErrorCode.InvalidState, "No project is open.");
                var plc = GetPlcSoftware(softwarePath);
                if (plc == null)
                    throw new PortalException(PortalErrorCode.NotFound, "PLC software not found at '" + softwarePath + "'.");
                if (string.IsNullOrWhiteSpace(tablePath))
                    throw new ArgumentException("Tag table path cannot be empty.", nameof(tablePath));

                var root = TryGetPropertyValue(plc, "TagTableGroup");
                if (root == null)
                    throw new PortalException(PortalErrorCode.NotFound, "PLC TagTableGroup is not exposed by this Openness object.");

                var parts = tablePath.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) throw new ArgumentException("Tag table path cannot be empty.", nameof(tablePath));
                var tableName = parts[parts.Length - 1];
                var groupPath = string.Join("/", parts.Take(parts.Length - 1));
                var group = string.IsNullOrEmpty(groupPath) ? root : TryResolveChildGroupByPath(root, groupPath);
                if (group == null)
                    throw new PortalException(PortalErrorCode.NotFound, "Tag table group not found at '" + groupPath + "'.");

                var tables = TryGetPropertyValue(group, "TagTables") as IEnumerable;
                if (tables == null)
                    throw new PortalException(PortalErrorCode.NotFound, "TagTables collection is unavailable at '" + groupPath + "'.");
                foreach (var table in tables)
                {
                    if (table == null) continue;
                    var name = TryGetPropertyValue(table, "Name")?.ToString();
                    if (string.Equals(name, tableName, StringComparison.OrdinalIgnoreCase))
                        return TryExportEngineeringObject(table, exportPath, out _);
                }
                throw new PortalException(PortalErrorCode.NotFound, "Tag table not found at '" + tablePath + "'.");
            });
        }

        private static void CollectTagTablePaths(
            object group,
            string parentPath,
            ICollection<string> output,
            ISet<object> visited,
            bool isRoot = false)
        {
            if (!visited.Add(group))
                throw new InvalidOperationException("Cycle detected while walking PLC tag-table groups.");

            var groupName = TryGetPropertyValue(group, "Name")?.ToString() ?? "";
            var path = isRoot || string.IsNullOrEmpty(groupName)
                ? (string.IsNullOrEmpty(parentPath) ? "" : parentPath)
                : parentPath + "/" + groupName;

            var tableCollection = TryGetPropertyValue(group, "TagTables") as IEnumerable;
            if (tableCollection == null)
                throw new InvalidOperationException("TagTables collection is unavailable on " + group.GetType().FullName + ".");
            foreach (var table in tableCollection)
            {
                if (table == null) continue;
                var name = TryGetPropertyValue(table, "Name")?.ToString();
                if (string.IsNullOrWhiteSpace(name))
                    throw new InvalidOperationException("A PLC tag table has no readable Name.");
                output.Add(string.IsNullOrEmpty(path) ? name! : path + "/" + name);
            }

            var groups = TryGetPropertyValue(group, "Groups") as IEnumerable;
            if (groups == null) return;
            foreach (var child in groups)
            {
                if (child != null) CollectTagTablePaths(child, path, output, visited);
            }
        }
    }
}
