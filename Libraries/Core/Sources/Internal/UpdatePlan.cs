/* ------------------------------------------------------------------------- */
//
// Copyright (c) 2010 CubeSoft, Inc.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU Lesser General Public License as
// published by the Free Software Foundation, either version 3 of the
// License, or (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU Lesser General Public License for more details.
//
// You should have received a copy of the GNU Lesser General Public License
// along with this program.  If not, see <http://www.gnu.org/licenses/>.
//
/* ------------------------------------------------------------------------- */
using System;
using System.Collections.Generic;
namespace Cube.FileSystem.SevenZip;

/// <summary>
/// 既存アーカイブと新規アイテムのマージ計画を表す。
/// 7-zip の UpdateItems に渡すインデックス空間を管理する。
/// </summary>
/// <remarks>
/// 7-zip の IArchiveUpdateCallback では、出力アーカイブ内の全アイテムを
/// 連続したインデックスで管理する。このクラスは既存アイテムの Keep/Replace と
/// 新規アイテムの Add を組み合わせた最終的なエントリ配列を構築する。
/// </remarks>
internal sealed class UpdatePlan
{
    #region Types

    /// <summary>
    /// 更新プラン内の1エントリを表す。
    /// </summary>
    internal readonly struct Entry
    {
        /// <summary>
        /// 新規または置換アイテムであるか（新しいデータ/プロパティが必要）を取得する。
        /// true の場合、GetUpdateItemInfo で newdata=1, newprop=1 を返す。
        /// false の場合は既存アーカイブからデータをそのままコピーする。
        /// </summary>
        public bool IsNewOrReplaced { get; init; }

        /// <summary>
        /// 既存アーカイブ内の元インデックスを取得する。
        /// 純粋な新規アイテム（既存エントリとの対応なし）の場合は uint.MaxValue。
        /// </summary>
        public uint OriginalIndex { get; init; }

        /// <summary>
        /// 新規アイテムリスト内のインデックスを取得する（新規/置換アイテム用）。
        /// 既存アイテムを保持する場合（IsNewOrReplaced=false）は -1。
        /// </summary>
        public int NewItemIndex { get; init; }

        /// <summary>
        /// 保持エントリをリネームする場合の新しい相対パスを取得する。
        /// null の場合はリネームなし。
        /// </summary>
        /// <remarks>
        /// 非 null の場合、UpdateCallback は該当エントリに対して
        /// newdata=0（既存データ再利用）+ newprop=1（新プロパティ適用）を返し、
        /// GetProperty の ItemPropId.Path では <see cref="RenameTo"/> を返す。
        /// </remarks>
        public string RenameTo { get; init; }
    }

    #endregion

    #region Constructors

    /// <summary>
    /// 既存アーカイブのアイテムと新規アイテムをマージした更新プランを生成する。
    /// </summary>
    /// <param name="existingCount">既存アーカイブ内のアイテム数。</param>
    /// <param name="existingPaths">既存インデックスから相対パスを取得する関数。</param>
    /// <param name="newItems">追加/置換する新規アイテムのリスト。</param>
    /// <param name="removeSet">削除対象の既存インデックスの集合。null の場合は削除なし。</param>
    public UpdatePlan(
        uint existingCount,
        Func<uint, string> existingPaths,
        IList<RawEntity> newItems,
        HashSet<uint> removeSet)
        : this(existingCount, existingPaths, newItems, removeSet, renameMap: null) { }

    /// <summary>
    /// rename マップを含む更新プランを生成する。
    /// </summary>
    /// <param name="existingCount">既存アーカイブ内のアイテム数。</param>
    /// <param name="existingPaths">既存インデックスから相対パスを取得する関数。</param>
    /// <param name="newItems">追加/置換する新規アイテムのリスト。</param>
    /// <param name="removeSet">削除対象の既存インデックスの集合。null の場合は削除なし。</param>
    /// <param name="renameMap">
    /// 既存インデックス → 新しい相対パス のマップ。値が null/empty のエントリは削除扱い。
    /// removeSet と両方で指定された場合は removeSet が優先される。
    /// </param>
    public UpdatePlan(
        uint existingCount,
        Func<uint, string> existingPaths,
        IList<RawEntity> newItems,
        HashSet<uint> removeSet,
        IReadOnlyDictionary<uint, string> renameMap)
    {
        var replaceMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < newItems.Count; i++)
            replaceMap[newItems[i].RelativeName.Replace('/', '\\')] = i;

        var entries = new List<Entry>();

        var usedNewIndices = new HashSet<int>();
        var replacedPaths = new HashSet<string>(StringComparer.Ordinal);
        var targets = FindReplaceTargets(existingCount, existingPaths, newItems, replaceMap, removeSet, renameMap);

        for (uint i = 0; i < existingCount; i++)
        {
            if (removeSet?.Contains(i) == true) continue;

            string renameTo = null;
            var hasRename = renameMap is not null && renameMap.TryGetValue(i, out renameTo);
            if (hasRename && string.IsNullOrEmpty(renameTo)) continue;

            var path = existingPaths(i).Replace('/', '\\');

            var effectivePath = hasRename ? renameTo.Replace('/', '\\') : path;

            if (targets.TryGetValue(i, out var newIdx))
            {
                entries.Add(new Entry
                {
                    IsNewOrReplaced = true,
                    OriginalIndex   = i,
                    NewItemIndex    = newIdx,
                });
                usedNewIndices.Add(newIdx);
                if (!hasRename) replacedPaths.Add(path);
            }
            else if (!hasRename && replacedPaths.Contains(path)) continue;
            else if (hasRename)
            {
                entries.Add(new Entry
                {
                    IsNewOrReplaced = false,
                    OriginalIndex   = i,
                    NewItemIndex    = -1,
                    RenameTo        = effectivePath,
                });
            }
            else
            {
                entries.Add(new Entry
                {
                    IsNewOrReplaced = false,
                    OriginalIndex   = i,
                    NewItemIndex    = -1,
                });
            }
        }

        for (var i = 0; i < newItems.Count; i++)
        {
            if (usedNewIndices.Contains(i)) continue;

            entries.Add(new Entry
            {
                IsNewOrReplaced = true,
                OriginalIndex   = uint.MaxValue,
                NewItemIndex    = i,
            });
        }

        ThrowIfRenameCollides(entries, existingPaths, newItems, renameMap);

        Entries = [.. entries];
    }

    #endregion

    #region Methods

    /// <summary>
    /// 同じ相対パス（大文字小文字は区別しない）のアイテムを、最後に追加されたものだけに絞る。
    /// </summary>
    /// <param name="src">追加順のアイテム。</param>
    /// <returns>元の順序を保った、パスの重複がないリスト。</returns>
    internal static IList<RawEntity> KeepLast(IList<RawEntity> src)
    {
        var last = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < src.Count; i++) last[src[i].RelativeName.Replace('/', '\\')] = i;
        if (last.Count == src.Count) return src;

        var dest = new List<RawEntity>(last.Count);
        for (var i = 0; i < src.Count; i++)
            if (last[src[i].RelativeName.Replace('/', '\\')] == i) dest.Add(src[i]);
        return dest;
    }

    /// <summary>
    /// 新規アイテムごとに、置換する既存エントリを 1 件ずつ選ぶ。
    /// </summary>
    /// <returns>既存インデックス → 新規アイテムのインデックス のマップ。</returns>
    /// <remarks>
    /// 大文字小文字まで一致する最初のエントリを優先し、無ければ区別せずに一致する最初のエントリを選ぶ。
    /// </remarks>
    private static Dictionary<uint, int> FindReplaceTargets(uint existingCount, Func<uint, string> existingPaths,
        IList<RawEntity> newItems, Dictionary<string, int> replaceMap,
        HashSet<uint> removeSet, IReadOnlyDictionary<uint, string> renameMap)
    {
        var found = new Dictionary<int, (uint Index, bool Exact)>();
        for (uint i = 0; i < existingCount; i++)
        {
            if (removeSet?.Contains(i) == true) continue;

            string renameTo = null;
            var hasRename = renameMap is not null && renameMap.TryGetValue(i, out renameTo);
            if (hasRename && string.IsNullOrEmpty(renameTo)) continue;

            var path = (hasRename ? renameTo : existingPaths(i)).Replace('/', '\\');
            if (!replaceMap.TryGetValue(path, out var newIdx)) continue;

            var exact = path == newItems[newIdx].RelativeName.Replace('/', '\\');
            if (!found.TryGetValue(newIdx, out var cur) || (exact && !cur.Exact)) found[newIdx] = (i, exact);
        }

        var dest = new Dictionary<uint, int>(found.Count);
        foreach (var kv in found) dest[kv.Value.Index] = kv.Key;
        return dest;
    }

    /// <summary>
    /// 削除名の集合から、削除対象となる既存インデックスの集合を収集する。
    /// </summary>
    /// <param name="existingPaths">既存インデックス順の相対パス ('\' 区切りに正規化済み)。</param>
    /// <param name="removeNames">削除名の集合 (呼び出し側が OrdinalIgnoreCase で構築する)。</param>
    /// <returns>削除対象のインデックス集合。削除名が空の場合は null。</returns>
    /// <remarks>
    /// path.StartsWith(name + "\\") は「path のいずれかの祖先ディレクトリが name と一致」と
    /// 同値なので、祖先を辿って完全一致 Set に問い合わせれば削除名の件数 R に依存しない
    /// (O(E × depth))。旧実装は非該当エントリ全件に対し prefixes を線形走査していたため
    /// 実質 O(E×R) で、E=10万・R=1万 で 10^9 回の StartsWith になっていた。
    /// </remarks>
    internal static HashSet<uint> CollectRemoveSet(
        IReadOnlyList<string> existingPaths, IReadOnlySet<string> removeNames)
    {
        if (removeNames.Count == 0) return null;

        var result = new HashSet<uint>();
        for (var i = 0; i < existingPaths.Count; i++)
        {
            var path = existingPaths[i];
            if (path.Length == 0) continue;

            var cursor = path;
            while (cursor.Length > 0)
            {
                if (removeNames.Contains(cursor)) { result.Add((uint)i); break; }

                var sep = cursor.LastIndexOf('\\');
                if (sep <= 0) break;
                cursor = cursor[..sep];
            }
        }
        return result;
    }

    /// <summary>
    /// 公開 API の renameMap (int キー) を UpdatePlan 用の uint キーへ正規化する。
    /// </summary>
    /// <param name="renameMap">既存インデックス → 新しい相対パス。null 可。</param>
    /// <param name="existingCount">既存アーカイブ内のアイテム数。</param>
    /// <param name="sanitize">rename 値をサニタイズする関数 (Zip Slip 生成側対策)。</param>
    /// <returns>正規化済みのマップ。入力が null または空の場合は null。</returns>
    /// <exception cref="ArgumentOutOfRangeException">キーが負、または既存アイテム数以上の場合。</exception>
    /// <exception cref="ArgumentException">サニタイズ後に空となる rename 値がある場合。</exception>
    /// <remarks>
    /// 範囲外のキーは誤ったインデックスの指定なので <see cref="ArgumentOutOfRangeException"/> で拒否する。
    /// 値が null/empty は「削除」意図なのでそのまま渡す (UpdatePlan 側で削除扱い)。
    /// </remarks>
    internal static Dictionary<uint, string> NormalizeRenameMap(
        IReadOnlyDictionary<int, string> renameMap, int existingCount, Func<string, string> sanitize)
    {
        if (renameMap is null || renameMap.Count == 0) return null;

        var result = new Dictionary<uint, string>(renameMap.Count);
        foreach (var kv in renameMap)
        {
            if (kv.Key < 0 || kv.Key >= existingCount) throw new ArgumentOutOfRangeException(
                nameof(renameMap), kv.Key,
                "The renameMap key must be a valid index of an existing archive entry.");
            if (string.IsNullOrEmpty(kv.Value))
            {
                result[(uint)kv.Key] = kv.Value;
                continue;
            }

            var sanitized = sanitize(kv.Value);
            if (string.IsNullOrEmpty(sanitized)) throw new ArgumentException(
                "The renamed archive path must contain at least one safe path segment.", nameof(renameMap));
            result[(uint)kv.Key] = sanitized;
        }
        return result;
    }

    #endregion

    #region Implementations

    /// <summary>
    /// rename に起因する出力パスの重複を検出し、<see cref="ArgumentException"/> で拒否する。
    /// </summary>
    /// <param name="entries">構築済みの出力エントリ。</param>
    /// <param name="existingPaths">既存インデックスから相対パスを取得する関数。</param>
    /// <param name="newItems">追加/置換する新規アイテムのリスト。</param>
    /// <param name="renameMap">既存インデックス → 新しい相対パス のマップ。</param>
    /// <remarks>
    /// <para>
    /// rename 先が保持される別エントリ (rename 後のパスを含む) と一致すると、7-Zip は
    /// 同名エントリを 2 つ持つ書庫を黙って生成する。展開時にどちらが残るかは展開側次第で、
    /// 利用者の意図 (rename) と無関係にデータが失われうるため、更新前に拒否する。
    /// rename 値が安全化後に空となる場合の <see cref="ArgumentException"/> と同じく、
    /// 不正な renameMap 入力として扱う。
    /// </para>
    /// <para>
    /// 判定は「重複したパスの持ち主に rename 由来のエントリ (rename のみ、または rename 先で
    /// Add に置換されたもの) が含まれる」場合に限る。既存書庫が元々持っている
    /// ケース違いの重複 (rename も Add も関与しない Keep 同士) は従来どおり許容する。
    /// 互いの名前の入れ替え (a → b, b → a) は出力上で重複しないため許容される。
    /// </para>
    /// </remarks>
    private static void ThrowIfRenameCollides(List<Entry> entries, Func<uint, string> existingPaths,
        IList<RawEntity> newItems, IReadOnlyDictionary<uint, string> renameMap)
    {
        if (renameMap is null || renameMap.Count == 0) return;

        var names = new Dictionary<string, (int Count, bool Renamed)>(entries.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var e in entries)
        {
            string name;
            if (e.IsNewOrReplaced) name = newItems[e.NewItemIndex].RelativeName.Replace('/', '\\');
            else if (e.RenameTo is not null) name = e.RenameTo;
            else name = existingPaths(e.OriginalIndex).Replace('/', '\\');

            var renamed = e.RenameTo is not null ||
                (e.OriginalIndex != uint.MaxValue && renameMap.ContainsKey(e.OriginalIndex));

            names.TryGetValue(name, out var cur);
            names[name] = (cur.Count + 1, cur.Renamed || renamed);
        }

        foreach (var kv in names)
        {
            if (kv.Value.Count > 1 && kv.Value.Renamed)
                throw new ArgumentException(
                    $"The renamed archive path '{kv.Key}' collides with another entry in the updated archive.",
                    nameof(renameMap));
        }
    }

    #endregion

    #region Properties

    /// <summary>
    /// 更新プランの全エントリを取得する。
    /// </summary>
    /// <remarks>
    /// インデックスは 7-zip UpdateItems コールバックの index 引数と対応する。
    /// </remarks>
    public Entry[] Entries { get; }

    /// <summary>
    /// 更新後のアーカイブ内の総アイテム数を取得する。
    /// </summary>
    /// <remarks>
    /// 削除されたアイテムはエントリに含まれないため、既存の Count より少なくなる場合がある。
    /// </remarks>
    public int TotalCount => Entries.Length;

    #endregion
}
