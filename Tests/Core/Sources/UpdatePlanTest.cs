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
using System.Linq;
using NUnit.Framework;

namespace Cube.FileSystem.SevenZip.Tests;

/// <summary>
/// UpdatePlan の出力エントリを値で比較するための射影。
/// </summary>
internal sealed record Slot(bool IsNew, uint Original, int NewIndex, string RenameTo);

/// <summary>
/// UpdatePlan のコンストラクターと衝突検出 (ThrowIfRenameCollides) を検証するテスト。
/// ディスクにも 7z.dll にも触れない純粋関数のテストである。
/// </summary>
[TestFixture]
internal class UpdatePlanTest
{
    #region Keep / Remove

    /// <summary>既存も新規も空なら、エントリは 0 件になる。</summary>
    [Test]
    public void NothingAtAll_ProducesNoEntries()
    {
        Assert.That(Plan([], []), Is.Empty);
    }

    /// <summary>変更の無い既存エントリは、そのまま保持される。</summary>
    [Test]
    public void UntouchedEntries_AreKept()
    {
        Assert.That(Plan(["a.txt", "b.txt"], []), Is.EqualTo(new[]
        {
            Keep(0),
            Keep(1),
        }));
    }

    /// <summary>removeSet に含まれる既存エントリは、出力に含まれない。</summary>
    [Test]
    public void ARemovedEntry_IsDropped()
    {
        Assert.That(Plan(["a.txt", "b.txt"], [], remove: [0u]), Is.EqualTo(new[]
        {
            Keep(1),
        }));
    }

    /// <summary>removeSet が null でも、全エントリが保持される。</summary>
    [Test]
    public void ANullRemoveSet_KeepsEverything()
    {
        Assert.That(Plan(["a.txt"], [], remove: null), Is.EqualTo(new[]
        {
            Keep(0),
        }));
    }

    /// <summary>removeSet と renameMap の両方に現れたエントリは、removeSet が優先されて削除される。</summary>
    [Test]
    public void ARemovedAndRenamedEntry_IsDropped()
    {
        var rename = new Dictionary<uint, string> { [0] = "x.txt" };
        Assert.That(Plan(["a.txt"], [], remove: [0u], rename: rename), Is.Empty);
    }

    /// <summary>TotalCount は出力エントリ数に一致する。</summary>
    [Test]
    public void TotalCount_IsTheNumberOfEntries()
    {
        var plan = new UpdatePlan(2, Paths("a.txt", "b.txt"), [New("c.txt")], new HashSet<uint> { 0u });
        Assert.That(plan.TotalCount, Is.EqualTo(2));
    }

    #endregion

    #region Rename

    /// <summary>rename 値が通常のパスなら、データを残してパスだけ差し替える。</summary>
    [Test]
    public void ARenamedEntry_KeepsDataWithNewPath()
    {
        var rename = new Dictionary<uint, string> { [0] = "x.txt" };
        Assert.That(Plan(["a.txt", "b.txt"], [], rename: rename), Is.EqualTo(new[]
        {
            Renamed(0, "x.txt"),
            Keep(1),
        }));
    }

    /// <summary>rename 値の '/' は '\' に正規化される。</summary>
    [Test]
    public void ARenameTargetWithSlash_IsNormalizedToBackslash()
    {
        var rename = new Dictionary<uint, string> { [0] = "d/x.txt" };
        Assert.That(Plan(["a.txt"], [], rename: rename), Is.EqualTo(new[]
        {
            Renamed(0, "d\\x.txt"),
        }));
    }

    /// <summary>rename 値が null なら、削除扱いになる。</summary>
    [Test]
    public void ANullRenameTarget_DropsTheEntry()
    {
        var rename = new Dictionary<uint, string> { [0] = null };
        Assert.That(Plan(["a.txt", "b.txt"], [], rename: rename), Is.EqualTo(new[]
        {
            Keep(1),
        }));
    }

    /// <summary>rename 値が空文字列なら、削除扱いになる。</summary>
    [Test]
    public void AnEmptyRenameTarget_DropsTheEntry()
    {
        var rename = new Dictionary<uint, string> { [0] = string.Empty };
        Assert.That(Plan(["a.txt", "b.txt"], [], rename: rename), Is.EqualTo(new[]
        {
            Keep(1),
        }));
    }

    /// <summary>空の renameMap は、何も変えない。</summary>
    [Test]
    public void AnEmptyRenameMap_KeepsEverything()
    {
        Assert.That(Plan(["a.txt"], [], rename: new Dictionary<uint, string>()), Is.EqualTo(new[]
        {
            Keep(0),
        }));
    }

    /// <summary>
    /// 既存インデックスの範囲外キーは、UpdatePlan 側では参照されず無視される
    /// (公開 API からは NormalizeRenameMap が範囲外キーを ArgumentOutOfRangeException で拒否するため届かないが、プラン単体の挙動を固定する)。
    /// </summary>
    [Test]
    public void ARenameKeyNobodyOwns_IsIgnored()
    {
        var rename = new Dictionary<uint, string> { [5] = "x.txt" };
        Assert.That(Plan(["a.txt"], [], rename: rename), Is.EqualTo(new[]
        {
            Keep(0),
        }));
    }

    #endregion

    #region Replace / Add

    /// <summary>既存と同じパスの新規アイテムは、既存エントリを置換する。</summary>
    [Test]
    public void ANewItemWithAnExistingPath_ReplacesIt()
    {
        Assert.That(Plan(["a.txt", "b.txt"], ["b.txt"]), Is.EqualTo(new[]
        {
            Keep(0),
            Replaced(1, 0),
        }));
    }

    /// <summary>大文字小文字だけ違うパスでも、置換として扱う。</summary>
    [Test]
    public void ANewItemWithADifferentCase_ReplacesIt()
    {
        Assert.That(Plan(["a.txt"], ["A.TXT"]), Is.EqualTo(new[]
        {
            Replaced(0, 0),
        }));
    }

    /// <summary>新規アイテムの '/' は '\' に正規化されて既存パスと照合される。</summary>
    [Test]
    public void ANewItemWithSlash_ReplacesTheBackslashEntry()
    {
        Assert.That(Plan(["d\\a.txt"], ["d/a.txt"]), Is.EqualTo(new[]
        {
            Replaced(0, 0),
        }));
    }

    /// <summary>既存パスの '/' は '\' に正規化されて新規アイテムと照合される。</summary>
    [Test]
    public void AnExistingPathWithSlash_IsReplacedByTheBackslashItem()
    {
        Assert.That(Plan(["d/a.txt"], ["d\\a.txt"]), Is.EqualTo(new[]
        {
            Replaced(0, 0),
        }));
    }

    /// <summary>一致する既存エントリが無い新規アイテムは、末尾へ追加される。</summary>
    [Test]
    public void ANewItemWithoutAMatch_IsAppended()
    {
        Assert.That(Plan(["a.txt"], ["c.txt"]), Is.EqualTo(new[]
        {
            Keep(0),
            Added(0),
        }));
    }

    /// <summary>既存が空なら、新規アイテムだけが順に並ぶ。</summary>
    [Test]
    public void NewItemsOnly_AreAppendedInOrder()
    {
        Assert.That(Plan([], ["a.txt", "b.txt"]), Is.EqualTo(new[]
        {
            Added(0),
            Added(1),
        }));
    }

    /// <summary>置換された新規アイテムは、末尾に二重に追加されない。</summary>
    [Test]
    public void AReplacingItem_IsNotAppendedAgain()
    {
        Assert.That(Plan(["a.txt"], ["a.txt", "b.txt"]), Is.EqualTo(new[]
        {
            Replaced(0, 0),
            Added(1),
        }));
    }

    /// <summary>
    /// 既存側に大文字小文字だけ違う重複があるとき、先にヒットした 1 件だけを置換し、残りは保持する。
    /// </summary>
    [Test]
    public void CaseOnlyDuplicatesInTheArchive_ReplaceTheFirstAndKeepTheRest()
    {
        Assert.That(Plan(["README", "readme"], ["README"]), Is.EqualTo(new[]
        {
            Replaced(0, 0),
            Keep(1),
        }));
    }

    /// <summary>rename 先が新規アイテムのパスと一致したら、rename 元は新規アイテムで置換される。</summary>
    [Test]
    public void ARenameToAnAddedPath_IsReplacedByTheAddedItem()
    {
        var rename = new Dictionary<uint, string> { [0] = "x.txt" };
        Assert.That(Plan(["a.txt", "b.txt"], ["x.txt"], rename: rename), Is.EqualTo(new[]
        {
            Replaced(0, 0),
            Keep(1),
        }));
    }

    /// <summary>rename 先と新規アイテムの照合も、大文字小文字を区別しない。</summary>
    [Test]
    public void ARenameToAnAddedPathWithADifferentCase_IsReplacedByTheAddedItem()
    {
        var rename = new Dictionary<uint, string> { [0] = "X.TXT" };
        Assert.That(Plan(["a.txt"], ["x.txt"], rename: rename), Is.EqualTo(new[]
        {
            Replaced(0, 0),
        }));
    }

    /// <summary>rename 元の旧パスと同じパスの Add は、rename 後のエントリとは別の新規エントリになる。</summary>
    [Test]
    public void AnAddOfTheOldPathOfARenamedEntry_IsANewEntry()
    {
        var rename = new Dictionary<uint, string> { [0] = "x.txt" };
        Assert.That(Plan(["a.txt"], ["a.txt"], rename: rename), Is.EqualTo(new[]
        {
            Renamed(0, "x.txt"),
            Added(0),
        }));
    }

    #endregion

    #region ThrowIfRenameCollides

    /// <summary>rename 先が保持される別エントリと一致したら、ArgumentException で拒否する。</summary>
    [Test]
    public void ARenameOntoAKeptEntry_Throws()
    {
        var rename = new Dictionary<uint, string> { [0] = "b.txt" };
        Assert.That(() => Plan(["a.txt", "b.txt"], [], rename: rename), Rejects());
    }

    /// <summary>衝突の判定は大文字小文字を区別しない。</summary>
    [Test]
    public void ARenameOntoAKeptEntryWithADifferentCase_Throws()
    {
        var rename = new Dictionary<uint, string> { [0] = "B.TXT" };
        Assert.That(() => Plan(["a.txt", "b.txt"], [], rename: rename), Rejects());
    }

    /// <summary>衝突の判定は '/' と '\' の違いを吸収する。</summary>
    [Test]
    public void ARenameOntoAKeptEntryWithASlash_Throws()
    {
        var rename = new Dictionary<uint, string> { [0] = "d/b.txt" };
        Assert.That(() => Plan(["a.txt", "d\\b.txt"], [], rename: rename), Rejects());
    }

    /// <summary>2 つのエントリを同じパスへ rename すると、拒否される。</summary>
    [Test]
    public void TwoRenamesToTheSamePath_Throws()
    {
        var rename = new Dictionary<uint, string> { [0] = "z.txt", [1] = "z.txt" };
        Assert.That(() => Plan(["a.txt", "b.txt"], [], rename: rename), Rejects());
    }

    /// <summary>
    /// rename 先で Add に置換されたエントリが、元から同じパスだった保持エントリと並ぶ場合も拒否される。
    /// </summary>
    [Test]
    public void ARenameReplacedByAnAddOntoAKeptPath_Throws()
    {
        var rename = new Dictionary<uint, string> { [0] = "b.txt" };
        Assert.That(() => Plan(["a.txt", "b.txt"], ["b.txt"], rename: rename), Rejects());
    }

    /// <summary>互いの名前の入れ替え (a → b, b → a) は、出力上重複しないので許可される。</summary>
    [Test]
    public void ASwapOfTwoNames_IsAllowed()
    {
        var rename = new Dictionary<uint, string> { [0] = "b.txt", [1] = "a.txt" };
        Assert.That(Plan(["a.txt", "b.txt"], [], rename: rename), Is.EqualTo(new[]
        {
            Renamed(0, "b.txt"),
            Renamed(1, "a.txt"),
        }));
    }

    /// <summary>rename 先と同じパスの既存エントリが削除されるなら、衝突しない。</summary>
    [Test]
    public void ARenameOntoARemovedEntry_IsAllowed()
    {
        var rename = new Dictionary<uint, string> { [0] = "b.txt" };
        Assert.That(Plan(["a.txt", "b.txt"], [], remove: [1u], rename: rename), Is.EqualTo(new[]
        {
            Renamed(0, "b.txt"),
        }));
    }

    /// <summary>rename に関与しない大文字小文字違いの既存重複 (Keep 同士) は、従来どおり許容される。</summary>
    [Test]
    public void CaseOnlyDuplicatesUnrelatedToTheRename_AreAllowed()
    {
        var rename = new Dictionary<uint, string> { [2] = "d.txt" };
        Assert.That(Plan(["README", "readme", "c.txt"], [], rename: rename), Is.EqualTo(new[]
        {
            Keep(0),
            Keep(1),
            Renamed(2, "d.txt"),
        }));
    }

    /// <summary>rename が無いときは、大文字小文字違いの既存重複を検査しない。</summary>
    [Test]
    public void CaseOnlyDuplicatesWithoutAnyRename_AreAllowed()
    {
        Assert.That(Plan(["README", "readme"], []), Is.EqualTo(new[]
        {
            Keep(0),
            Keep(1),
        }));
    }

    #endregion

    #region Exact duplicates

    /// <summary>完全に同じ名前の既存エントリが複数あるとき、置換後は 1 件だけになる。</summary>
    [Test]
    public void ExactDuplicatesInTheArchive_AreAllReplacedByOne()
    {
        Assert.That(Plan(["a.txt", "b.txt", "a.txt"], ["a.txt"]), Is.EqualTo(new[]
        {
            Replaced(0, 0),
            Keep(1),
        }));
    }

    /// <summary>大文字小文字まで一致するエントリを優先して置換し、表記だけが違うエントリは保持する。</summary>
    [Test]
    public void AnExactMatch_IsReplacedBeforeACaseOnlyMatch()
    {
        Assert.That(Plan(["README", "readme", "readme"], ["readme"]), Is.EqualTo(new[]
        {
            Keep(0),
            Replaced(1, 0),
        }));
    }

    /// <summary>表記だけが違うエントリが複数あっても、置換対象と完全に同名でなければ保持する。</summary>
    [Test]
    public void CaseOnlyDuplicatesAroundTheExactMatch_AreKept()
    {
        Assert.That(Plan(["README", "readme", "README"], ["readme"]), Is.EqualTo(new[]
        {
            Keep(0),
            Replaced(1, 0),
            Keep(2),
        }));
    }

    #endregion

    #region KeepLast

    /// <summary>同じパスのアイテムは、大文字小文字と区切り文字の違いを無視して最後の 1 件だけが残る。</summary>
    [Test]
    public void KeepLast_KeepsOnlyTheLastItemOfEachPath()
    {
        var a = New(@"d\a.txt");
        var b = New("b.txt");
        var c = New("D/A.txt");

        Assert.That(UpdatePlan.KeepLast([a, b, c]), Is.EqualTo(new[] { b, c }));
    }

    /// <summary>重複が無ければ、元のリストをそのまま返す。</summary>
    [Test]
    public void KeepLast_WithoutDuplicates_ReturnsTheSameList()
    {
        IList<RawEntity> src = [New("a.txt"), New("b.txt")];
        Assert.That(UpdatePlan.KeepLast(src), Is.SameAs(src));
    }

    #endregion

    #region Helpers

    /// <summary>プランを作り、出力エントリを値の列へ射影する。</summary>
    private static Slot[] Plan(string[] existing, string[] added,
        HashSet<uint> remove = null, Dictionary<uint, string> rename = null)
    {
        var plan = new UpdatePlan((uint)existing.Length, Paths(existing),
            [.. added.Select(New)], remove, rename);
        return [.. plan.Entries.Select(e => new Slot(e.IsNewOrReplaced, e.OriginalIndex, e.NewItemIndex, e.RenameTo))];
    }

    private static Func<uint, string> Paths(params string[] existing) => i => existing[i];

    private static RawEntity New(string name) => new("dummy", name);

    private static Slot Keep(uint original) => new(false, original, -1, null);

    private static Slot Renamed(uint original, string to) => new(false, original, -1, to);

    private static Slot Replaced(uint original, int newIndex) => new(true, original, newIndex, null);

    private static Slot Added(int newIndex) => new(true, uint.MaxValue, newIndex, null);

    private static NUnit.Framework.Constraints.Constraint Rejects() =>
        Throws.TypeOf<ArgumentException>().With.Property(nameof(ArgumentException.ParamName)).EqualTo("renameMap");

    #endregion
}

/// <summary>
/// UpdatePlan.CollectRemoveSet (削除名 → 削除対象インデックス) を検証するテスト。
/// </summary>
[TestFixture]
internal class CollectRemoveSetTest
{
    /// <summary>削除名が空なら、削除対象の集合を作らず null を返す。</summary>
    [Test]
    public void NoRemoveNames_ReturnsNull()
    {
        Assert.That(UpdatePlan.CollectRemoveSet(["a.txt"], Names()), Is.Null);
    }

    /// <summary>既存エントリが空なら、空の集合を返す。</summary>
    [Test]
    public void NoEntries_ReturnsAnEmptySet()
    {
        Assert.That(UpdatePlan.CollectRemoveSet([], Names("a.txt")), Is.Empty);
    }

    /// <summary>パスが完全一致したエントリだけが対象になる。</summary>
    [Test]
    public void AnExactMatch_IsCollected()
    {
        Assert.That(UpdatePlan.CollectRemoveSet(["a.txt", "b.txt"], Names("b.txt")), Is.EquivalentTo(new[] { 1u }));
    }

    /// <summary>削除名がディレクトリなら、配下のすべてのエントリが対象になる。</summary>
    [Test]
    public void ADirectoryName_CollectsAllDescendants()
    {
        var paths = new[] { "d", "d\\a.txt", "d\\e\\b.txt", "x.txt" };
        Assert.That(UpdatePlan.CollectRemoveSet(paths, Names("d")), Is.EquivalentTo(new[] { 0u, 1u, 2u }));
    }

    /// <summary>削除名は大文字小文字を区別せず照合される (集合の比較子に従う)。</summary>
    [Test]
    public void ADirectoryNameWithADifferentCase_StillMatches()
    {
        Assert.That(UpdatePlan.CollectRemoveSet(["d\\a.txt"], Names("D")), Is.EquivalentTo(new[] { 0u }));
    }

    /// <summary>区切り文字の境界に当たらない前方一致は対象にならない。</summary>
    [Test]
    public void APrefixThatIsNotASegment_IsNotCollected()
    {
        Assert.That(UpdatePlan.CollectRemoveSet(["dd\\a.txt"], Names("d")), Is.Empty);
    }

    /// <summary>子の名前を削除しても、親ディレクトリのエントリは対象にならない。</summary>
    [Test]
    public void AChildName_DoesNotCollectTheParent()
    {
        Assert.That(UpdatePlan.CollectRemoveSet(["d", "d\\a.txt"], Names("d\\a.txt")), Is.EquivalentTo(new[] { 1u }));
    }

    /// <summary>空のパスのエントリは、読み飛ばされる。</summary>
    [Test]
    public void AnEmptyPath_IsSkipped()
    {
        Assert.That(UpdatePlan.CollectRemoveSet(["", "a.txt"], Names("a.txt")), Is.EquivalentTo(new[] { 1u }));
    }

    /// <summary>複数の削除名は、それぞれの該当を合わせて収集する。</summary>
    [Test]
    public void SeveralRemoveNames_AreCombined()
    {
        var paths = new[] { "a.txt", "d\\b.txt", "c.txt" };
        Assert.That(UpdatePlan.CollectRemoveSet(paths, Names("a.txt", "d")), Is.EquivalentTo(new[] { 0u, 1u }));
    }

    private static HashSet<string> Names(params string[] names) => new(names, StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// UpdatePlan.NormalizeRenameMap (公開 API の renameMap → プラン用の uint キー) を検証するテスト。
/// </summary>
[TestFixture]
internal class NormalizeRenameMapTest
{
    /// <summary>null の renameMap は、null のまま返る。</summary>
    [Test]
    public void ANullMap_ReturnsNull()
    {
        Assert.That(UpdatePlan.NormalizeRenameMap(null, 3, Same), Is.Null);
    }

    /// <summary>空の renameMap は、null として返る。</summary>
    [Test]
    public void AnEmptyMap_ReturnsNull()
    {
        Assert.That(UpdatePlan.NormalizeRenameMap(new Dictionary<int, string>(), 3, Same), Is.Null);
    }

    /// <summary>通常のキーと値は、uint キーへ写される。</summary>
    [Test]
    public void AValidEntry_IsConvertedToAnUnsignedKey()
    {
        var map = new Dictionary<int, string> { [1] = "x.txt" };
        Assert.That(UpdatePlan.NormalizeRenameMap(map, 3, Same), Is.EqualTo(new Dictionary<uint, string> { [1] = "x.txt" }));
    }

    /// <summary>先頭 (0) のキーは範囲内として残る。</summary>
    [Test]
    public void TheFirstIndex_IsKept()
    {
        var map = new Dictionary<int, string> { [0] = "x.txt" };
        Assert.That(UpdatePlan.NormalizeRenameMap(map, 3, Same), Is.EqualTo(new Dictionary<uint, string> { [0] = "x.txt" }));
    }

    /// <summary>末尾 (件数 - 1) のキーは範囲内として残る。</summary>
    [Test]
    public void TheLastIndex_IsKept()
    {
        var map = new Dictionary<int, string> { [2] = "x.txt" };
        Assert.That(UpdatePlan.NormalizeRenameMap(map, 3, Same), Is.EqualTo(new Dictionary<uint, string> { [2] = "x.txt" }));
    }

    /// <summary>値はサニタイズ関数を通った結果で格納される。</summary>
    [Test]
    public void AValue_IsStoredAsSanitized()
    {
        var map = new Dictionary<int, string> { [0] = "x.txt" };
        Assert.That(UpdatePlan.NormalizeRenameMap(map, 3, s => "safe\\" + s),
            Is.EqualTo(new Dictionary<uint, string> { [0] = "safe\\x.txt" }));
    }

    /// <summary>値が null のキーは、削除の意図としてそのまま渡る。</summary>
    [Test]
    public void ANullValue_IsPassedThrough()
    {
        var map = new Dictionary<int, string> { [0] = null };
        Assert.That(UpdatePlan.NormalizeRenameMap(map, 3, Same), Is.EqualTo(new Dictionary<uint, string> { [0] = null }));
    }

    /// <summary>値が空文字列のキーは、削除の意図としてそのまま渡る。</summary>
    [Test]
    public void AnEmptyValue_IsPassedThrough()
    {
        var map = new Dictionary<int, string> { [0] = string.Empty };
        Assert.That(UpdatePlan.NormalizeRenameMap(map, 3, Same), Is.EqualTo(new Dictionary<uint, string> { [0] = string.Empty }));
    }

    /// <summary>null/空の値には、サニタイズ関数を呼ばない。</summary>
    [Test]
    public void ADeleteIntent_DoesNotCallTheSanitizer()
    {
        var map = new Dictionary<int, string> { [0] = null, [1] = string.Empty };
        Assert.That(UpdatePlan.NormalizeRenameMap(map, 3, _ => throw new InvalidOperationException()),
            Has.Count.EqualTo(2));
    }

    /// <summary>サニタイズ後に空になる値は、ArgumentException (renameMap) で拒否される。</summary>
    [Test]
    public void AValueThatSanitizesToEmpty_Throws()
    {
        var map = new Dictionary<int, string> { [0] = "..\\.." };
        Assert.That(() => UpdatePlan.NormalizeRenameMap(map, 3, _ => string.Empty),
            Throws.TypeOf<ArgumentException>().With.Property(nameof(ArgumentException.ParamName)).EqualTo("renameMap"));
    }

    /// <summary>サニタイズ後に null になる値も、同じく拒否される。</summary>
    [Test]
    public void AValueThatSanitizesToNull_Throws()
    {
        var map = new Dictionary<int, string> { [0] = "..\\.." };
        Assert.That(() => UpdatePlan.NormalizeRenameMap(map, 3, _ => null),
            Throws.TypeOf<ArgumentException>().With.Property(nameof(ArgumentException.ParamName)).EqualTo("renameMap"));
    }

    #region 範囲外キーの拒否

    /// <summary>
    /// 範囲外のキーは ArgumentOutOfRangeException で拒否する
    /// (ArchiveWriter.Update(Stream, ...) の XML コメントは「index 範囲は検証する」と記述している)。
    /// </summary>
    [Test]
    public void AKeyBeyondTheLastIndex_ShouldThrowOutOfRange()
    {
        var map = new Dictionary<int, string> { [3] = "x.txt" };
        Assert.That(() => UpdatePlan.NormalizeRenameMap(map, 3, Same), Throws.TypeOf<ArgumentOutOfRangeException>());
    }

    /// <summary>負のキーも ArgumentOutOfRangeException で拒否する。</summary>
    [Test]
    public void ANegativeKey_ShouldThrowOutOfRange()
    {
        var map = new Dictionary<int, string> { [-1] = "x.txt" };
        Assert.That(() => UpdatePlan.NormalizeRenameMap(map, 3, Same), Throws.TypeOf<ArgumentOutOfRangeException>());
    }

    #endregion

    private static string Same(string s) => s;
}
