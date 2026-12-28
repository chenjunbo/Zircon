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

        /// <summary>
        /// The shop (StoreInfo) as the new data has it, in game, whatever the hot-reload switch says (user 2026-12-29: an
        /// item added to the shop shows the next time the shop is opened). The client only shows the shop and the server
        /// prices every purchase, so changed and removed rows apply too: changed values are copied, new rows added and
        /// rows gone from the new data emptied (no item, unavailable). A row whose item the data in use lacks gets no item
        /// until that item is loaded. Returns how many rows changed.
        /// </summary>
        public static int SyncStore(Session current, Session loaded)
        {
            var target = current.GetCollection<Library.SystemModels.StoreInfo>();
            var source = loaded.GetCollection<Library.SystemModels.StoreInfo>();
            var items = current.GetCollection<Library.SystemModels.ItemInfo>();
            if (target == null || source == null) return 0;

            int changed = 0;
            var have = target.Binding.ToDictionary(s => s.Index);
            var keep = new HashSet<int>();
            foreach (var row in source.Binding.OrderBy(s => s.Index).ToList())
            {
                keep.Add(row.Index);
                if (!have.TryGetValue(row.Index, out var ob))
                {
                    int top = target.Index;
                    target.Index = row.Index - 1;
                    ob = target.CreateNewObject();
                    target.Index = Math.Max(top, row.Index);
                }
                var item = row.Item == null ? null : items.Binding.FirstOrDefault(i => i.Index == row.Item.Index);
                if (ob.Item != item || ob.Price != row.Price || ob.HuntGoldPrice != row.HuntGoldPrice || ob.Filter != row.Filter
                    || ob.Available != row.Available || ob.Duration != row.Duration)
                {
                    ob.Item = item;
                    ob.Price = row.Price;
                    ob.HuntGoldPrice = row.HuntGoldPrice;
                    ob.Filter = row.Filter;
                    ob.Available = row.Available;
                    ob.Duration = row.Duration;
                    changed++;
                }
            }
            foreach (var ob in target.Binding.Where(s => !keep.Contains(s.Index) && (s.Item != null || s.Available)).ToList())
            {
                ob.Item = null;
                ob.Available = false;
                changed++;
            }
            return changed;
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
