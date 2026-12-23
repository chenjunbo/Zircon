using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using MirDB;
using Library.MirDB;

namespace Library
{
    /// <summary>
    /// Decision 12 ③: loads the rows of newly downloaded game data into the data the client is already using, without
    /// leaving the game. Only rows the loaded data does not have yet are added (same table, same index); values of
    /// existing rows are left as they are (they apply from the next login), so nothing the client holds is replaced.
    /// </summary>
    public static class ClientDataMerge
    {
        /// <summary>Adds the rows of <paramref name="loaded"/> missing from <paramref name="current"/>. Returns how many were added.</summary>
        public static int AddNewRows(Session current, Session loaded)
        {
            var types = typeof(Library.SystemModels.ItemInfo).Assembly.GetTypes()
                .Where(t => t.IsSubclassOf(typeof(DBObject)) && !t.IsAbstract && t.GetCustomAttribute<UserObjectAttribute>() == null && t.GetConstructor(Type.EmptyTypes) != null)
                .OrderBy(t => t.FullName).ToList();

            // Pass 1: create every new row with its index, so rows can point at each other in pass 2.
            var created = new List<(DBObject Target, DBObject Source)>();
            foreach (Type type in types)
            {
                ADBCollection target, source;
                try { target = current.GetCollection(type); source = loaded.GetCollection(type); }
                catch (Exception) { continue; }
                if (target == null || source == null) continue;

                var have = new HashSet<int>(target.GetObjects().Select(o => o.Index));
                PropertyInfo counter = target.GetType().GetProperty("Index");
                MethodInfo create = target.GetType().GetMethod("CreateNewObject");
                foreach (DBObject row in source.GetObjects().Where(o => !have.Contains(o.Index)).OrderBy(o => o.Index).ToList())
                {
                    int top = (int)counter.GetValue(target);
                    counter.SetValue(target, row.Index - 1);
                    var ob = (DBObject)create.Invoke(target, null);
                    counter.SetValue(target, Math.Max(top, row.Index));
                    created.Add((ob, row));
                }
            }

            // Pass 2: copy the values; references point at the row with the same index in the data in use.
            foreach (var (target, source) in created)
            {
                foreach (PropertyInfo p in Fields(target.GetType()))
                {
                    object value = p.GetValue(source);
                    if (value is DBObject link)
                    {
                        ADBCollection collection;
                        try { collection = current.GetCollection(link.GetType()); } catch (Exception) { continue; }
                        value = collection?.GetObjectByIndex(link.Index);
                        if (value == null) continue;
                    }
                    else if (value is Array array) value = array.Clone();
                    else if (value is System.Collections.BitArray bits) value = new System.Collections.BitArray(bits);
                    try { p.SetValue(target, value); } catch (Exception) { }
                }
            }

            // Derived values (item / monster stat totals) of the new rows and the rows they belong to.
            var touched = new HashSet<DBObject>(created.Select(c => c.Target));
            foreach (DBObject ob in touched.ToList())
                foreach (PropertyInfo p in Fields(ob.GetType()))
                    if (p.GetValue(ob) is DBObject owner) touched.Add(owner);
            foreach (DBObject ob in touched)
            {
                try { ob.GetType().GetMethod("StatsChanged", BindingFlags.Public | BindingFlags.Instance, Type.EmptyTypes)?.Invoke(ob, null); }
                catch (Exception) { }
            }

            foreach (var (target, _) in created)
                if (target is Library.SystemModels.ItemInfo item) Globals.ForgetMissingItem(item.Index);
            return created.Count;
        }

        private static readonly Dictionary<Type, List<PropertyInfo>> FieldCache = new();

        private static List<PropertyInfo> Fields(Type type)
        {
            lock (FieldCache)
            {
                if (FieldCache.TryGetValue(type, out var list)) return list;
                list = type.GetProperties(BindingFlags.FlattenHierarchy | BindingFlags.Public | BindingFlags.Instance)
                    .Where(p => p.CanRead && p.CanWrite && p.SetMethod?.IsPublic == true && p.GetIndexParameters().Length == 0
                                && p.Name != nameof(DBObject.Index) && p.Name != nameof(DBObject.IsTemporary)
                                && p.GetCustomAttribute<IgnorePropertyAttribute>() == null && p.GetCustomAttribute<MigrationPropertyAttribute>() == null
                                && !(p.PropertyType.IsGenericType))
                    .ToList();
                return FieldCache[type] = list;
            }
        }
    }
}
