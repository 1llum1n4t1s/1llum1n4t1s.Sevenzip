/* ------------------------------------------------------------------------- */
//
// Copyright (c) 2010 CubeSoft, Inc.
//
// Licensed under the Apache License, Version 2.0 (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
//  http://www.apache.org/licenses/LICENSE-2.0
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.
//
/* ------------------------------------------------------------------------- */
using System;
using System.Collections.Generic;
using System.IO;
namespace Cube.FileSystem.SevenZip.Tests;

// コールバックのテストが共有する fake。7z.dll を使わずに、コールバックの境界を駆動する。

/// <summary>受け取った進捗を記録する IProgress。</summary>
internal sealed class RecordingProgress : IProgress<Report>
{
    /// <summary>報告を受けた直後に呼ばれる処理（Cancel の操作など）。</summary>
    public Action<Report> Handler { get; init; }

    /// <summary>受け取った報告の一覧。</summary>
    public List<Report> Reports { get; } = [];

    public void Report(Report value)
    {
        Reports.Add(value);
        Handler?.Invoke(value);
    }
}

/// <summary>CallbackBase の保護メンバーを、テストから呼べる形で公開する。</summary>
internal sealed class CallbackProbe : CallbackBase
{
    public CallbackProbe(IProgress<Report> progress = null) : base(progress) { }

    public int RunFunc(Func<int> func, ProgressState state, Entity entity) => Run(func, state, entity);

    public void Push(Exception error) => PushException(error);

    protected override void Dispose(bool disposing) { }
}

/// <summary>IInArchive の fake。エントリごとのプロパティを辞書で返し、指定した失敗を投げる。</summary>
internal sealed unsafe class FakeInArchive : IInArchive
{
    /// <summary>(インデックス, プロパティ) ごとの値。string / uint / ulong / bool / DateTime を指定する。</summary>
    public Dictionary<(uint Index, ItemPropId Pid), object> Values { get; } = [];

    /// <summary>GetProperty が投げる例外を、(インデックス, プロパティ) ごとに決める。null なら投げない。</summary>
    public Func<uint, ItemPropId, Exception> Failure { get; set; }

    public void GetProperty(uint index, ItemPropId pid, ref PropVariant value)
    {
        var error = Failure?.Invoke(index, pid);
        if (error is not null) throw error;

        switch (Values.GetValueOrDefault((index, pid)))
        {
            case string s:   value.Set(s); break;
            case uint u:     value.Set(u); break;
            case ulong ul:   value.Set(ul); break;
            case bool b:     value.Set(b); break;
            case DateTime d: value.Set(d); break;
            default:         value.Clear(); break;
        }
    }

    public int Open(IInStream stream, IntPtr max, IArchiveOpenCallback callback) => throw new NotSupportedException();
    public void Close() { }
    public uint GetNumberOfItems() => throw new NotSupportedException();
    public int Extract(uint* indexes, uint count, int test, IArchiveExtractCallback callback) =>
        throw new NotSupportedException();
    public void GetArchiveProperty(ArchivePropId aid, ref PropVariant value) => throw new NotSupportedException();
    public uint GetNumberOfProperties() => throw new NotSupportedException();
    public void GetPropertyInfo(uint index, out string name, out ItemPropId pid, out ushort type) =>
        throw new NotSupportedException();
    public uint GetNumberOfArchiveProperties() => throw new NotSupportedException();
    public void GetArchivePropertyInfo(uint index, out string name, out ItemPropId pid, out ushort type) =>
        throw new NotSupportedException();
}

/// <summary>Dispose で指定した例外を投げる Stream。投げる前に、基底の Dispose を済ませる。</summary>
internal sealed class FailingDisposeStream : MemoryStream
{
    public FailingDisposeStream(Exception error) => _error = error;

    /// <summary>Dispose が呼ばれた回数。</summary>
    public int Disposed { get; private set; }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        Disposed++;
        if (_error is not null) throw _error;
    }

    private readonly Exception _error;
}
