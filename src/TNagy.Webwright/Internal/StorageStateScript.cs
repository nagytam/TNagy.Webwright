namespace TNagy.Webwright.Internal;

/// <summary>
/// Reads and writes localStorage and IndexedDB. IndexedDB holds structured clones, which JSON cannot express, so
/// values that are not plain JSON are wrapped in objects whose single key names their type.
/// </summary>
internal static class StorageStateScript
{
    public const string Collect = """
        async (includeIndexedDb) => {
          const result = { origin: location.origin, localStorage: Object.keys(localStorage).map(name => ({ name, value: localStorage.getItem(name) })) };
          if (!includeIndexedDb) return result;

          const base64 = buffer => {
            const bytes = new Uint8Array(buffer);
            let text = '';
            for (let i = 0; i < bytes.length; i += 0x8000) text += String.fromCharCode(...bytes.subarray(i, i + 0x8000));
            return btoa(text);
          };
          const request = r => new Promise((resolve, reject) => { r.onsuccess = () => resolve(r.result); r.onerror = () => reject(r.error); });

          const encode = async (value, seen) => {
            if (value === null || typeof value === 'string' || typeof value === 'boolean') return value;
            if (value === undefined) return { u: 1 };
            if (typeof value === 'number') return Number.isFinite(value) && !Object.is(value, -0) ? value : { n: Object.is(value, -0) ? '-0' : String(value) };
            if (typeof value === 'bigint') return { bi: value.toString() };
            if (seen.has(value)) return { ref: seen.get(value) };
            const id = seen.size;
            seen.set(value, id);
            const type = Object.prototype.toString.call(value).slice(8, -1);
            const entries = async () => {
              const out = [];
              for (const key of Object.keys(value)) out.push([key, await encode(value[key], seen)]);
              return out;
            };
            switch (type) {
              case 'Object': return { o: await entries(), id };
              case 'Array': return { a: await entries(), length: value.length, id };
              case 'Date': return { d: Number.isNaN(value.getTime()) ? null : value.getTime(), id };
              case 'RegExp': return { re: [value.source, value.flags], id };
              case 'ArrayBuffer': return { ab: base64(value), id };
              case 'Map': {
                const out = [];
                for (const [k, v] of value) out.push([await encode(k, seen), await encode(v, seen)]);
                return { m: out, id };
              }
              case 'Set': {
                const out = [];
                for (const v of value) out.push(await encode(v, seen));
                return { s: out, id };
              }
              case 'Blob': return { blob: [value.type, base64(await value.arrayBuffer())], id };
              case 'File': return { file: [value.name, value.type, value.lastModified, base64(await value.arrayBuffer())], id };
            }
            if (ArrayBuffer.isView(value)) {
              // The buffer is encoded as its own value, so that views sharing one still share it.
              return { view: [type, await encode(value.buffer, seen), value.byteOffset, type === 'DataView' ? value.byteLength : value.length], id };
            }
            throw new Error(`Cannot save an IndexedDB value of type ${type}.`);
          };

          result.indexedDB = [];
          for (const info of await indexedDB.databases()) {
            const db = await request(indexedDB.open(info.name));
            try {
              const database = { name: db.name, version: db.version, stores: [] };
              for (const storeName of db.objectStoreNames) {
                const store = db.transaction(storeName, 'readonly').objectStore(storeName);
                const [keys, values] = await Promise.all([request(store.getAllKeys()), request(store.getAll())]);
                const indexes = [...store.indexNames].map(n => store.index(n))
                  .map(i => ({ name: i.name, keyPath: i.keyPath, unique: i.unique, multiEntry: i.multiEntry }));
                const records = [];
                for (let i = 0; i < keys.length; i++) {
                  const record = { value: await encode(values[i], new Map()) };
                  if (store.keyPath === null) record.key = await encode(keys[i], new Map());
                  records.push(record);
                }
                database.stores.push({ name: storeName, keyPath: store.keyPath, autoIncrement: store.autoIncrement, indexes, records });
              }
              result.indexedDB.push(database);
            } finally {
              db.close();
            }
          }
          return result;
        }
        """;

    public const string Restore = """
        async (state) => {
          for (const { name, value } of state.localStorage || []) localStorage.setItem(name, value);

          const buffer = text => {
            const raw = atob(text);
            const bytes = new Uint8Array(raw.length);
            for (let i = 0; i < raw.length; i++) bytes[i] = raw.charCodeAt(i);
            return bytes.buffer;
          };
          const decode = (node, refs) => {
            if (node === null || typeof node !== 'object') return node;
            if ('ref' in node) return refs.get(node.ref);
            if ('u' in node) return undefined;
            if ('n' in node) return Number(node.n);
            if ('bi' in node) return BigInt(node.bi);
            const keep = value => { refs.set(node.id, value); return value; };
            const fill = (target, entries) => {
              for (const [key, child] of entries) {
                Object.defineProperty(target, key, { value: decode(child, refs), writable: true, enumerable: true, configurable: true });
              }
              return target;
            };
            if ('o' in node) return fill(keep({}), node.o);
            if ('a' in node) return fill(keep(new Array(node.length)), node.a);
            if ('d' in node) return keep(new Date(node.d === null ? NaN : node.d));
            if ('re' in node) return keep(new RegExp(node.re[0], node.re[1]));
            if ('ab' in node) return keep(buffer(node.ab));
            if ('m' in node) {
              const map = keep(new Map());
              for (const [k, v] of node.m) map.set(decode(k, refs), decode(v, refs));
              return map;
            }
            if ('s' in node) {
              const set = keep(new Set());
              for (const v of node.s) set.add(decode(v, refs));
              return set;
            }
            if ('blob' in node) return keep(new Blob([buffer(node.blob[1])], { type: node.blob[0] }));
            if ('file' in node) return keep(new File([buffer(node.file[3])], node.file[0], { type: node.file[1], lastModified: node.file[2] }));
            if ('view' in node) {
              const [type, data, offset, length] = node.view;
              return keep(new globalThis[type](decode(data, refs), offset, length));
            }
            throw new Error('Unknown value in the storage state.');
          };

          for (const database of state.indexedDB || []) {
            const open = indexedDB.open(database.name, database.version);
            open.onupgradeneeded = () => {
              for (const s of database.stores) {
                const store = open.result.createObjectStore(s.name, { keyPath: s.keyPath ?? null, autoIncrement: s.autoIncrement });
                for (const i of s.indexes) store.createIndex(i.name, i.keyPath, { unique: i.unique, multiEntry: i.multiEntry });
              }
            };
            const db = await new Promise((resolve, reject) => { open.onsuccess = () => resolve(open.result); open.onerror = () => reject(open.error); });
            try {
              for (const s of database.stores) {
                if (!s.records.length) continue;
                const transaction = db.transaction(s.name, 'readwrite');
                const store = transaction.objectStore(s.name);
                for (const record of s.records) {
                  const value = decode(record.value, new Map());
                  if ('key' in record) store.put(value, decode(record.key, new Map()));
                  else store.put(value);
                }
                await new Promise((resolve, reject) => { transaction.oncomplete = resolve; transaction.onabort = () => reject(transaction.error); });
              }
            } finally {
              db.close();
            }
          }
        }
        """;
}
