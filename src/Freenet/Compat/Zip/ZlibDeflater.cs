namespace Freenet.Compat.Zip;

/// <summary>
/// A raw DEFLATE compressor that produces exactly the same output as zlib (1.2.x/1.3, as used by
/// java.util.zip.Deflater on Windows, macOS and most Linux distributions). Freenet keys are hashes
/// of the compressed data, so the same file must compress to the same bytes as on a Java node;
/// .NET's own DeflateStream (zlib-ng since .NET 9) produces different output. This is a direct
/// port of zlib's deflate.c and trees.c (by way of pako, a line-by-line JavaScript port of zlib
/// 1.2.8). Output goes straight to a stream; there is no output-buffer limit.
/// </summary>
public sealed class ZlibDeflater
{
    public const int Z_DEFAULT_COMPRESSION = -1;
    public const int Z_DEFAULT_STRATEGY = 0;
    public const int Z_FILTERED = 1;
    public const int Z_HUFFMAN_ONLY = 2;
    public const int Z_RLE = 3;
    public const int Z_FIXED = 4;

    private const int Z_NO_FLUSH = 0;
    private const int Z_FINISH = 4;

    private const int LENGTH_CODES = 29;
    private const int LITERALS = 256;
    private const int L_CODES = LITERALS + 1 + LENGTH_CODES;
    private const int D_CODES = 30;
    private const int BL_CODES = 19;
    private const int HEAP_SIZE = 2 * L_CODES + 1;
    private const int MAX_BITS = 15;
    private const int MIN_MATCH = 3;
    private const int MAX_MATCH = 258;
    private const int MIN_LOOKAHEAD = MAX_MATCH + MIN_MATCH + 1;
    private const int Buf_size = 16;
    private const int MAX_BL_BITS = 7;
    private const int END_BLOCK = 256;
    private const int REP_3_6 = 16;
    private const int REPZ_3_10 = 17;
    private const int REPZ_11_138 = 18;
    private const int STORED_BLOCK = 0;
    private const int STATIC_TREES = 1;
    private const int DYN_TREES = 2;

    private enum BlockState
    {
        NeedMore = 1,
        BlockDone = 2,
        FinishStarted = 3,
        FinishDone = 4,
    }

    private static readonly int[] extra_lbits = [0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0];
    private static readonly int[] extra_dbits = [0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13];
    private static readonly int[] extra_blbits = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 3, 7];
    private static readonly int[] bl_order = [16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15];

    private static readonly int[] static_ltree = new int[(L_CODES + 2) * 2];
    private static readonly int[] static_dtree = new int[D_CODES * 2];
    private static readonly int[] _dist_code = new int[512];
    private static readonly int[] _length_code = new int[MAX_MATCH - MIN_MATCH + 1];
    private static readonly int[] base_length = new int[LENGTH_CODES];
    private static readonly int[] base_dist = new int[D_CODES];

    private sealed class StaticTreeDesc(int[] staticTree, int[] extraBits, int extraBase, int elems, int maxLength)
    {
        public readonly int[] static_tree = staticTree;
        public readonly int[] extra_bits = extraBits;
        public readonly int extra_base = extraBase;
        public readonly int elems = elems;
        public readonly int max_length = maxLength;
        public readonly bool has_stree = staticTree != null && staticTree.Length > 0;
    }

    private sealed class TreeDesc(int[] dynTree, StaticTreeDesc statDesc)
    {
        public readonly int[] dyn_tree = dynTree;
        public int max_code;
        public readonly StaticTreeDesc stat_desc = statDesc;
    }

    private static readonly StaticTreeDesc static_l_desc;
    private static readonly StaticTreeDesc static_d_desc;
    private static readonly StaticTreeDesc static_bl_desc;

    private readonly record struct Config(int good_length, int max_lazy, int nice_length, int max_chain, int func);

    // func: 0 = stored, 1 = fast, 2 = slow
    private static readonly Config[] configuration_table =
    [
        new(0, 0, 0, 0, 0),
        new(4, 4, 8, 4, 1),
        new(4, 5, 16, 8, 1),
        new(4, 6, 32, 32, 1),
        new(4, 4, 16, 16, 2),
        new(8, 16, 32, 32, 2),
        new(8, 16, 128, 128, 2),
        new(8, 32, 128, 256, 2),
        new(32, 128, 258, 1024, 2),
        new(32, 258, 258, 4096, 2),
    ];

    static ZlibDeflater()
    {
        // tr_static_init
        var bl_count = new int[MAX_BITS + 1];
        int length = 0, code, n;
        for (code = 0; code < LENGTH_CODES - 1; code++)
        {
            base_length[code] = length;
            for (n = 0; n < (1 << extra_lbits[code]); n++) _length_code[length++] = code;
        }
        _length_code[length - 1] = code;
        int dist = 0;
        for (code = 0; code < 16; code++)
        {
            base_dist[code] = dist;
            for (n = 0; n < (1 << extra_dbits[code]); n++) _dist_code[dist++] = code;
        }
        dist >>= 7;
        for (; code < D_CODES; code++)
        {
            base_dist[code] = dist << 7;
            for (n = 0; n < (1 << (extra_dbits[code] - 7)); n++) _dist_code[256 + dist++] = code;
        }
        n = 0;
        while (n <= 143) { static_ltree[n * 2 + 1] = 8; n++; bl_count[8]++; }
        while (n <= 255) { static_ltree[n * 2 + 1] = 9; n++; bl_count[9]++; }
        while (n <= 279) { static_ltree[n * 2 + 1] = 7; n++; bl_count[7]++; }
        while (n <= 287) { static_ltree[n * 2 + 1] = 8; n++; bl_count[8]++; }
        gen_codes(static_ltree, L_CODES + 1, bl_count);
        for (n = 0; n < D_CODES; n++)
        {
            static_dtree[n * 2 + 1] = 5;
            static_dtree[n * 2] = bi_reverse(n, 5);
        }
        static_l_desc = new StaticTreeDesc(static_ltree, extra_lbits, LITERALS + 1, L_CODES, MAX_BITS);
        static_d_desc = new StaticTreeDesc(static_dtree, extra_dbits, 0, D_CODES, MAX_BITS);
        static_bl_desc = new StaticTreeDesc([], extra_blbits, 0, BL_CODES, MAX_BL_BITS);
    }

    // ---- stream state ----
    private readonly Stream output;
    private byte[] input = [];
    private int next_in;
    private int avail_in;
    private bool finished;

    // ---- deflate state ----
    private readonly byte[] pending_buf;
    private int pending;
    private readonly int w_size, w_bits, w_mask;
    private readonly byte[] window;
    private readonly int window_size;
    private readonly int[] prev;
    private readonly int[] head;
    private int ins_h;
    private readonly int hash_size, hash_bits, hash_mask, hash_shift;
    private int block_start;
    private int match_length;
    private int prev_match;
    private bool match_available;
    private int strstart;
    private int match_start;
    private int lookahead;
    private int prev_length;
    private readonly int max_chain_length;
    private readonly int max_lazy_match;
    private readonly int level;
    private readonly int strategy;
    private readonly int good_match;
    private readonly int nice_match;
    private readonly int[] dyn_ltree = new int[HEAP_SIZE * 2];
    private readonly int[] dyn_dtree = new int[(2 * D_CODES + 1) * 2];
    private readonly int[] bl_tree = new int[(2 * BL_CODES + 1) * 2];
    private readonly TreeDesc l_desc, d_desc, bl_desc;
    private readonly int[] bl_count = new int[MAX_BITS + 1];
    private readonly int[] heap = new int[2 * L_CODES + 1];
    private int heap_len, heap_max;
    private readonly int[] depth = new int[2 * L_CODES + 1];
    private readonly int l_buf;
    private readonly int lit_bufsize;
    private int last_lit;
    private readonly int d_buf;
    private int opt_len, static_len;
    private int matches;
    private int insert;
    private int bi_buf, bi_valid;
    private readonly int func;

    /// <summary>Raw deflate (no zlib or gzip wrapper): java.util.zip.Deflater(level, nowrap = true).</summary>
    /// <param name="output">Where compressed data is written.</param>
    /// <param name="level">0-9, or -1 for the default (6).</param>
    public ZlibDeflater(Stream output, int level = Z_DEFAULT_COMPRESSION, int windowBits = 15, int memLevel = 8, int strategy = Z_DEFAULT_STRATEGY)
    {
        this.output = output;
        if (level == Z_DEFAULT_COMPRESSION) level = 6;
        if (memLevel < 1 || memLevel > 9 || windowBits < 8 || windowBits > 15 || level < 0 || level > 9 || strategy < 0 || strategy > Z_FIXED)
            throw new ArgumentException("Bad deflate parameters");
        if (windowBits == 8) windowBits = 9;
        w_bits = windowBits;
        w_size = 1 << w_bits;
        w_mask = w_size - 1;
        hash_bits = memLevel + 7;
        hash_size = 1 << hash_bits;
        hash_mask = hash_size - 1;
        hash_shift = (hash_bits + MIN_MATCH - 1) / MIN_MATCH;
        window = new byte[w_size * 2];
        head = new int[hash_size];
        prev = new int[w_size];
        lit_bufsize = 1 << (memLevel + 6);
        pending_buf = new byte[lit_bufsize * 4];
        d_buf = lit_bufsize;
        l_buf = 3 * lit_bufsize;
        this.level = level;
        this.strategy = strategy;

        // deflateReset: _tr_init + lm_init
        l_desc = new TreeDesc(dyn_ltree, static_l_desc);
        d_desc = new TreeDesc(dyn_dtree, static_d_desc);
        bl_desc = new TreeDesc(bl_tree, static_bl_desc);
        bi_buf = 0;
        bi_valid = 0;
        init_block();

        window_size = 2 * w_size;
        Config c = configuration_table[level];
        max_lazy_match = c.max_lazy;
        good_match = c.good_length;
        nice_match = c.nice_length;
        max_chain_length = c.max_chain;
        func = strategy == Z_HUFFMAN_ONLY ? 3 : strategy == Z_RLE ? 4 : c.func;
        strstart = 0;
        block_start = 0;
        lookahead = 0;
        insert = 0;
        match_length = prev_length = MIN_MATCH - 1;
        match_available = false;
        ins_h = 0;
    }

    /// <summary>Total uncompressed bytes consumed.</summary>
    public long TotalIn { get; private set; }

    /// <summary>Total compressed bytes written.</summary>
    public long TotalOut { get; private set; }

    /// <summary>Compress these bytes (output may be held back until more input or Finish()).</summary>
    public void Write(byte[] buf, int offset, int count)
    {
        if (finished) throw new InvalidOperationException("Deflater already finished");
        if (count == 0) return;
        input = buf;
        next_in = offset;
        avail_in = count;
        while (avail_in != 0 || lookahead != 0)
        {
            BlockState bstate = RunBlock(Z_NO_FLUSH);
            if (bstate == BlockState.NeedMore && avail_in == 0) break;
        }
        input = [];
    }

    /// <summary>Compress whatever remains and write the final block.</summary>
    public void Finish()
    {
        if (finished) return;
        avail_in = 0;
        while (true)
        {
            BlockState bstate = RunBlock(Z_FINISH);
            if (bstate == BlockState.FinishDone) break;
        }
        flush_pending();
        finished = true;
    }

    public bool IsFinished => finished;

    private BlockState RunBlock(int flush) => func switch
    {
        0 => deflate_stored(flush),
        1 => deflate_fast(flush),
        2 => deflate_slow(flush),
        3 => deflate_huff(flush),
        _ => deflate_rle(flush),
    };

    // ---------------- deflate.c ----------------

    private void flush_pending()
    {
        if (pending == 0) return;
        output.Write(pending_buf, 0, pending);
        TotalOut += pending;
        pending = 0;
    }

    private void flush_block_only(bool last)
    {
        _tr_flush_block(block_start >= 0 ? block_start : -1, strstart - block_start, last);
        block_start = strstart;
        flush_pending();
    }

    private int read_buf(byte[] buf, int start, int size)
    {
        int len = avail_in;
        if (len > size) len = size;
        if (len == 0) return 0;
        avail_in -= len;
        Buffer.BlockCopy(input, next_in, buf, start, len);
        next_in += len;
        TotalIn += len;
        return len;
    }

    private int longest_match(int cur_match)
    {
        int chain_length = max_chain_length;
        int scan = strstart;
        int match;
        int len;
        int best_len = prev_length;
        int nice = nice_match;
        int limit = strstart > w_size - MIN_LOOKAHEAD ? strstart - (w_size - MIN_LOOKAHEAD) : 0;
        byte[] win = window;
        int strend = strstart + MAX_MATCH;
        byte scan_end1 = win[scan + best_len - 1];
        byte scan_end = win[scan + best_len];

        if (prev_length >= good_match) chain_length >>= 2;
        if (nice > lookahead) nice = lookahead;

        do
        {
            match = cur_match;
            if (win[match + best_len] != scan_end || win[match + best_len - 1] != scan_end1 || win[match] != win[scan] || win[++match] != win[scan + 1])
                continue;
            scan += 2;
            match++;
            // The window has MAX_MATCH spare bytes beyond the data (window_size = 2*w_size and
            // strstart < window_size - MIN_LOOKAHEAD), as in zlib.
            while (win[++scan] == win[++match] && win[++scan] == win[++match] &&
                   win[++scan] == win[++match] && win[++scan] == win[++match] &&
                   win[++scan] == win[++match] && win[++scan] == win[++match] &&
                   win[++scan] == win[++match] && win[++scan] == win[++match] &&
                   scan < strend)
            {
            }
            len = MAX_MATCH - (strend - scan);
            scan = strend - MAX_MATCH;
            if (len > best_len)
            {
                match_start = cur_match;
                best_len = len;
                if (len >= nice) break;
                scan_end1 = win[scan + best_len - 1];
                scan_end = win[scan + best_len];
            }
        } while ((cur_match = prev[cur_match & w_mask]) > limit && --chain_length != 0);

        return best_len <= lookahead ? best_len : lookahead;
    }

    private void fill_window()
    {
        int p, n, m, more, str;
        do
        {
            more = window_size - lookahead - strstart;
            if (strstart >= w_size + (w_size - MIN_LOOKAHEAD))
            {
                Buffer.BlockCopy(window, w_size, window, 0, w_size);
                match_start -= w_size;
                strstart -= w_size;
                block_start -= w_size;
                n = hash_size;
                p = n;
                do
                {
                    m = head[--p];
                    head[p] = m >= w_size ? m - w_size : 0;
                } while (--n != 0);
                n = w_size;
                p = n;
                do
                {
                    m = prev[--p];
                    prev[p] = m >= w_size ? m - w_size : 0;
                } while (--n != 0);
                more += w_size;
            }
            if (avail_in == 0) break;

            n = read_buf(window, strstart + lookahead, more);
            lookahead += n;

            if (lookahead + insert >= MIN_MATCH)
            {
                str = strstart - insert;
                ins_h = window[str];
                ins_h = ((ins_h << hash_shift) ^ window[str + 1]) & hash_mask;
                while (insert != 0)
                {
                    ins_h = ((ins_h << hash_shift) ^ window[str + MIN_MATCH - 1]) & hash_mask;
                    prev[str & w_mask] = head[ins_h];
                    head[ins_h] = str;
                    str++;
                    insert--;
                    if (lookahead + insert < MIN_MATCH) break;
                }
            }
        } while (lookahead < MIN_LOOKAHEAD && avail_in != 0);
    }

    private BlockState deflate_stored(int flush)
    {
        int max_block_size = 0xffff;
        if (max_block_size > pending_buf.Length - 5) max_block_size = pending_buf.Length - 5;
        while (true)
        {
            if (lookahead <= 1)
            {
                fill_window();
                if (lookahead == 0 && flush == Z_NO_FLUSH) return BlockState.NeedMore;
                if (lookahead == 0) break;
            }
            strstart += lookahead;
            lookahead = 0;
            int max_start = block_start + max_block_size;
            if (strstart == 0 || strstart >= max_start)
            {
                lookahead = strstart - max_start;
                strstart = max_start;
                flush_block_only(false);
            }
            if (strstart - block_start >= w_size - MIN_LOOKAHEAD) flush_block_only(false);
        }
        insert = 0;
        if (flush == Z_FINISH)
        {
            flush_block_only(true);
            return BlockState.FinishDone;
        }
        if (strstart > block_start) flush_block_only(false);
        return BlockState.NeedMore;
    }

    private BlockState deflate_fast(int flush)
    {
        int hash_head;
        bool bflush;
        while (true)
        {
            if (lookahead < MIN_LOOKAHEAD)
            {
                fill_window();
                if (lookahead < MIN_LOOKAHEAD && flush == Z_NO_FLUSH) return BlockState.NeedMore;
                if (lookahead == 0) break;
            }
            hash_head = 0;
            if (lookahead >= MIN_MATCH)
            {
                ins_h = ((ins_h << hash_shift) ^ window[strstart + MIN_MATCH - 1]) & hash_mask;
                hash_head = prev[strstart & w_mask] = head[ins_h];
                head[ins_h] = strstart;
            }
            if (hash_head != 0 && strstart - hash_head <= w_size - MIN_LOOKAHEAD) match_length = longest_match(hash_head);
            if (match_length >= MIN_MATCH)
            {
                bflush = _tr_tally(strstart - match_start, match_length - MIN_MATCH);
                lookahead -= match_length;
                if (match_length <= max_lazy_match && lookahead >= MIN_MATCH)
                {
                    match_length--;
                    do
                    {
                        strstart++;
                        ins_h = ((ins_h << hash_shift) ^ window[strstart + MIN_MATCH - 1]) & hash_mask;
                        prev[strstart & w_mask] = head[ins_h];
                        head[ins_h] = strstart;
                    } while (--match_length != 0);
                    strstart++;
                }
                else
                {
                    strstart += match_length;
                    match_length = 0;
                    ins_h = window[strstart];
                    ins_h = ((ins_h << hash_shift) ^ window[strstart + 1]) & hash_mask;
                }
            }
            else
            {
                bflush = _tr_tally(0, window[strstart]);
                lookahead--;
                strstart++;
            }
            if (bflush) flush_block_only(false);
        }
        insert = strstart < MIN_MATCH - 1 ? strstart : MIN_MATCH - 1;
        if (flush == Z_FINISH)
        {
            flush_block_only(true);
            return BlockState.FinishDone;
        }
        if (last_lit != 0) flush_block_only(false);
        return BlockState.BlockDone;
    }

    private BlockState deflate_slow(int flush)
    {
        int hash_head;
        bool bflush;
        int max_insert;
        while (true)
        {
            if (lookahead < MIN_LOOKAHEAD)
            {
                fill_window();
                if (lookahead < MIN_LOOKAHEAD && flush == Z_NO_FLUSH) return BlockState.NeedMore;
                if (lookahead == 0) break;
            }
            hash_head = 0;
            if (lookahead >= MIN_MATCH)
            {
                ins_h = ((ins_h << hash_shift) ^ window[strstart + MIN_MATCH - 1]) & hash_mask;
                hash_head = prev[strstart & w_mask] = head[ins_h];
                head[ins_h] = strstart;
            }
            prev_length = match_length;
            prev_match = match_start;
            match_length = MIN_MATCH - 1;

            if (hash_head != 0 && prev_length < max_lazy_match && strstart - hash_head <= w_size - MIN_LOOKAHEAD)
            {
                match_length = longest_match(hash_head);
                if (match_length <= 5 && (strategy == Z_FILTERED || (match_length == MIN_MATCH && strstart - match_start > 4096)))
                    match_length = MIN_MATCH - 1;
            }

            if (prev_length >= MIN_MATCH && match_length <= prev_length)
            {
                max_insert = strstart + lookahead - MIN_MATCH;
                bflush = _tr_tally(strstart - 1 - prev_match, prev_length - MIN_MATCH);
                lookahead -= prev_length - 1;
                prev_length -= 2;
                do
                {
                    if (++strstart <= max_insert)
                    {
                        ins_h = ((ins_h << hash_shift) ^ window[strstart + MIN_MATCH - 1]) & hash_mask;
                        prev[strstart & w_mask] = head[ins_h];
                        head[ins_h] = strstart;
                    }
                } while (--prev_length != 0);
                match_available = false;
                match_length = MIN_MATCH - 1;
                strstart++;
                if (bflush) flush_block_only(false);
            }
            else if (match_available)
            {
                bflush = _tr_tally(0, window[strstart - 1]);
                if (bflush) flush_block_only(false);
                strstart++;
                lookahead--;
            }
            else
            {
                match_available = true;
                strstart++;
                lookahead--;
            }
        }
        if (match_available)
        {
            _tr_tally(0, window[strstart - 1]);
            match_available = false;
        }
        insert = strstart < MIN_MATCH - 1 ? strstart : MIN_MATCH - 1;
        if (flush == Z_FINISH)
        {
            flush_block_only(true);
            return BlockState.FinishDone;
        }
        if (last_lit != 0) flush_block_only(false);
        return BlockState.BlockDone;
    }

    private BlockState deflate_rle(int flush)
    {
        bool bflush;
        while (true)
        {
            if (lookahead <= MAX_MATCH)
            {
                fill_window();
                if (lookahead <= MAX_MATCH && flush == Z_NO_FLUSH) return BlockState.NeedMore;
                if (lookahead == 0) break;
            }
            match_length = 0;
            if (lookahead >= MIN_MATCH && strstart > 0)
            {
                int scan = strstart - 1;
                byte p = window[scan];
                if (p == window[++scan] && p == window[++scan] && p == window[++scan])
                {
                    int strend = strstart + MAX_MATCH;
                    while (p == window[++scan] && p == window[++scan] && p == window[++scan] && p == window[++scan] &&
                           p == window[++scan] && p == window[++scan] && p == window[++scan] && p == window[++scan] &&
                           scan < strend)
                    {
                    }
                    match_length = MAX_MATCH - (strend - scan);
                    if (match_length > lookahead) match_length = lookahead;
                }
            }
            if (match_length >= MIN_MATCH)
            {
                bflush = _tr_tally(1, match_length - MIN_MATCH);
                lookahead -= match_length;
                strstart += match_length;
                match_length = 0;
            }
            else
            {
                bflush = _tr_tally(0, window[strstart]);
                lookahead--;
                strstart++;
            }
            if (bflush) flush_block_only(false);
        }
        insert = 0;
        if (flush == Z_FINISH)
        {
            flush_block_only(true);
            return BlockState.FinishDone;
        }
        if (last_lit != 0) flush_block_only(false);
        return BlockState.BlockDone;
    }

    private BlockState deflate_huff(int flush)
    {
        bool bflush;
        while (true)
        {
            if (lookahead == 0)
            {
                fill_window();
                if (lookahead == 0)
                {
                    if (flush == Z_NO_FLUSH) return BlockState.NeedMore;
                    break;
                }
            }
            match_length = 0;
            bflush = _tr_tally(0, window[strstart]);
            lookahead--;
            strstart++;
            if (bflush) flush_block_only(false);
        }
        insert = 0;
        if (flush == Z_FINISH)
        {
            flush_block_only(true);
            return BlockState.FinishDone;
        }
        if (last_lit != 0) flush_block_only(false);
        return BlockState.BlockDone;
    }

    // ---------------- trees.c ----------------

    private static int d_code(int dist) => dist < 256 ? _dist_code[dist] : _dist_code[256 + (dist >>> 7)];

    private void put_short(int w)
    {
        pending_buf[pending++] = (byte)w;
        pending_buf[pending++] = (byte)(w >>> 8);
    }

    private void send_bits(int value, int length)
    {
        if (bi_valid > Buf_size - length)
        {
            bi_buf |= (value << bi_valid) & 0xffff;
            put_short(bi_buf);
            bi_buf = value >> (Buf_size - bi_valid);
            bi_valid += length - Buf_size;
        }
        else
        {
            bi_buf |= (value << bi_valid) & 0xffff;
            bi_valid += length;
        }
    }

    private void send_code(int c, int[] tree) => send_bits(tree[c * 2], tree[c * 2 + 1]);

    private static int bi_reverse(int code, int len)
    {
        int res = 0;
        do
        {
            res |= code & 1;
            code >>>= 1;
            res <<= 1;
        } while (--len > 0);
        return res >>> 1;
    }

    private void gen_bitlen(TreeDesc desc)
    {
        int[] tree = desc.dyn_tree;
        int max_code = desc.max_code;
        int[] stree = desc.stat_desc.static_tree;
        bool has_stree = desc.stat_desc.has_stree;
        int[] extra = desc.stat_desc.extra_bits;
        int @base = desc.stat_desc.extra_base;
        int max_length = desc.stat_desc.max_length;
        int h, n, m, bits, xbits, f;
        int overflow = 0;

        for (bits = 0; bits <= MAX_BITS; bits++) bl_count[bits] = 0;
        tree[heap[heap_max] * 2 + 1] = 0;
        for (h = heap_max + 1; h < HEAP_SIZE; h++)
        {
            n = heap[h];
            bits = tree[tree[n * 2 + 1] * 2 + 1] + 1;
            if (bits > max_length)
            {
                bits = max_length;
                overflow++;
            }
            tree[n * 2 + 1] = bits;
            if (n > max_code) continue;
            bl_count[bits]++;
            xbits = 0;
            if (n >= @base) xbits = extra[n - @base];
            f = tree[n * 2];
            opt_len += f * (bits + xbits);
            if (has_stree) static_len += f * (stree[n * 2 + 1] + xbits);
        }
        if (overflow == 0) return;
        do
        {
            bits = max_length - 1;
            while (bl_count[bits] == 0) bits--;
            bl_count[bits]--;
            bl_count[bits + 1] += 2;
            bl_count[max_length]--;
            overflow -= 2;
        } while (overflow > 0);
        for (bits = max_length; bits != 0; bits--)
        {
            n = bl_count[bits];
            while (n != 0)
            {
                m = heap[--h];
                if (m > max_code) continue;
                if (tree[m * 2 + 1] != bits)
                {
                    opt_len += (bits - tree[m * 2 + 1]) * tree[m * 2];
                    tree[m * 2 + 1] = bits;
                }
                n--;
            }
        }
    }

    private static void gen_codes(int[] tree, int max_code, int[] bl_count)
    {
        var next_code = new int[MAX_BITS + 1];
        int code = 0;
        for (int bits = 1; bits <= MAX_BITS; bits++) next_code[bits] = code = (code + bl_count[bits - 1]) << 1;
        for (int n = 0; n <= max_code; n++)
        {
            int len = tree[n * 2 + 1];
            if (len == 0) continue;
            tree[n * 2] = bi_reverse(next_code[len]++, len);
        }
    }

    private void init_block()
    {
        for (int n = 0; n < L_CODES; n++) dyn_ltree[n * 2] = 0;
        for (int n = 0; n < D_CODES; n++) dyn_dtree[n * 2] = 0;
        for (int n = 0; n < BL_CODES; n++) bl_tree[n * 2] = 0;
        dyn_ltree[END_BLOCK * 2] = 1;
        opt_len = static_len = 0;
        last_lit = matches = 0;
    }

    private void bi_windup()
    {
        if (bi_valid > 8) put_short(bi_buf);
        else if (bi_valid > 0) pending_buf[pending++] = (byte)bi_buf;
        bi_buf = 0;
        bi_valid = 0;
    }

    private void copy_block(int buf, int len, bool header)
    {
        bi_windup();
        if (header)
        {
            put_short(len);
            put_short(~len);
        }
        Buffer.BlockCopy(window, buf, pending_buf, pending, len);
        pending += len;
    }

    private static bool smaller(int[] tree, int n, int m, int[] depth) =>
        tree[n * 2] < tree[m * 2] || (tree[n * 2] == tree[m * 2] && depth[n] <= depth[m]);

    private void pqdownheap(int[] tree, int k)
    {
        int v = heap[k];
        int j = k << 1;
        while (j <= heap_len)
        {
            if (j < heap_len && smaller(tree, heap[j + 1], heap[j], depth)) j++;
            if (smaller(tree, v, heap[j], depth)) break;
            heap[k] = heap[j];
            k = j;
            j <<= 1;
        }
        heap[k] = v;
    }

    private void compress_block(int[] ltree, int[] dtree)
    {
        int dist, lc, lx = 0, code, extra;
        if (last_lit != 0)
        {
            do
            {
                dist = (pending_buf[d_buf + lx * 2] << 8) | pending_buf[d_buf + lx * 2 + 1];
                lc = pending_buf[l_buf + lx];
                lx++;
                if (dist == 0)
                {
                    send_code(lc, ltree);
                }
                else
                {
                    code = _length_code[lc];
                    send_code(code + LITERALS + 1, ltree);
                    extra = extra_lbits[code];
                    if (extra != 0)
                    {
                        lc -= base_length[code];
                        send_bits(lc, extra);
                    }
                    dist--;
                    code = d_code(dist);
                    send_code(code, dtree);
                    extra = extra_dbits[code];
                    if (extra != 0)
                    {
                        dist -= base_dist[code];
                        send_bits(dist, extra);
                    }
                }
            } while (lx < last_lit);
        }
        send_code(END_BLOCK, ltree);
    }

    private void build_tree(TreeDesc desc)
    {
        int[] tree = desc.dyn_tree;
        int[] stree = desc.stat_desc.static_tree;
        bool has_stree = desc.stat_desc.has_stree;
        int elems = desc.stat_desc.elems;
        int n, m;
        int max_code = -1;
        int node;

        heap_len = 0;
        heap_max = HEAP_SIZE;
        for (n = 0; n < elems; n++)
        {
            if (tree[n * 2] != 0)
            {
                heap[++heap_len] = max_code = n;
                depth[n] = 0;
            }
            else
            {
                tree[n * 2 + 1] = 0;
            }
        }
        while (heap_len < 2)
        {
            node = heap[++heap_len] = max_code < 2 ? ++max_code : 0;
            tree[node * 2] = 1;
            depth[node] = 0;
            opt_len--;
            if (has_stree) static_len -= stree[node * 2 + 1];
        }
        desc.max_code = max_code;
        for (n = heap_len >> 1; n >= 1; n--) pqdownheap(tree, n);
        node = elems;
        do
        {
            n = heap[1];
            heap[1] = heap[heap_len--];
            pqdownheap(tree, 1);
            m = heap[1];
            heap[--heap_max] = n;
            heap[--heap_max] = m;
            tree[node * 2] = tree[n * 2] + tree[m * 2];
            depth[node] = (depth[n] >= depth[m] ? depth[n] : depth[m]) + 1;
            tree[n * 2 + 1] = tree[m * 2 + 1] = node;
            heap[1] = node++;
            pqdownheap(tree, 1);
        } while (heap_len >= 2);
        heap[--heap_max] = heap[1];
        gen_bitlen(desc);
        gen_codes(tree, max_code, bl_count);
    }

    private void scan_tree(int[] tree, int max_code)
    {
        int prevlen = -1, curlen, nextlen = tree[1], count = 0, max_count = 7, min_count = 4;
        if (nextlen == 0)
        {
            max_count = 138;
            min_count = 3;
        }
        tree[(max_code + 1) * 2 + 1] = 0xffff;
        for (int n = 0; n <= max_code; n++)
        {
            curlen = nextlen;
            nextlen = tree[(n + 1) * 2 + 1];
            if (++count < max_count && curlen == nextlen) continue;
            if (count < min_count) bl_tree[curlen * 2] += count;
            else if (curlen != 0)
            {
                if (curlen != prevlen) bl_tree[curlen * 2]++;
                bl_tree[REP_3_6 * 2]++;
            }
            else if (count <= 10) bl_tree[REPZ_3_10 * 2]++;
            else bl_tree[REPZ_11_138 * 2]++;
            count = 0;
            prevlen = curlen;
            if (nextlen == 0) { max_count = 138; min_count = 3; }
            else if (curlen == nextlen) { max_count = 6; min_count = 3; }
            else { max_count = 7; min_count = 4; }
        }
    }

    private void send_tree(int[] tree, int max_code)
    {
        int prevlen = -1, curlen, nextlen = tree[1], count = 0, max_count = 7, min_count = 4;
        if (nextlen == 0)
        {
            max_count = 138;
            min_count = 3;
        }
        for (int n = 0; n <= max_code; n++)
        {
            curlen = nextlen;
            nextlen = tree[(n + 1) * 2 + 1];
            if (++count < max_count && curlen == nextlen) continue;
            if (count < min_count)
            {
                do { send_code(curlen, bl_tree); } while (--count != 0);
            }
            else if (curlen != 0)
            {
                if (curlen != prevlen)
                {
                    send_code(curlen, bl_tree);
                    count--;
                }
                send_code(REP_3_6, bl_tree);
                send_bits(count - 3, 2);
            }
            else if (count <= 10)
            {
                send_code(REPZ_3_10, bl_tree);
                send_bits(count - 3, 3);
            }
            else
            {
                send_code(REPZ_11_138, bl_tree);
                send_bits(count - 11, 7);
            }
            count = 0;
            prevlen = curlen;
            if (nextlen == 0) { max_count = 138; min_count = 3; }
            else if (curlen == nextlen) { max_count = 6; min_count = 3; }
            else { max_count = 7; min_count = 4; }
        }
    }

    private int build_bl_tree()
    {
        int max_blindex;
        scan_tree(dyn_ltree, l_desc.max_code);
        scan_tree(dyn_dtree, d_desc.max_code);
        build_tree(bl_desc);
        for (max_blindex = BL_CODES - 1; max_blindex >= 3; max_blindex--)
            if (bl_tree[bl_order[max_blindex] * 2 + 1] != 0) break;
        opt_len += 3 * (max_blindex + 1) + 5 + 5 + 4;
        return max_blindex;
    }

    private void send_all_trees(int lcodes, int dcodes, int blcodes)
    {
        send_bits(lcodes - 257, 5);
        send_bits(dcodes - 1, 5);
        send_bits(blcodes - 4, 4);
        for (int rank = 0; rank < blcodes; rank++) send_bits(bl_tree[bl_order[rank] * 2 + 1], 3);
        send_tree(dyn_ltree, lcodes - 1);
        send_tree(dyn_dtree, dcodes - 1);
    }

    private void _tr_stored_block(int buf, int stored_len, bool last)
    {
        send_bits((STORED_BLOCK << 1) + (last ? 1 : 0), 3);
        copy_block(buf, stored_len, true);
    }

    private void _tr_flush_block(int buf, int stored_len, bool last)
    {
        int opt_lenb, static_lenb;
        int max_blindex = 0;
        if (level > 0)
        {
            build_tree(l_desc);
            build_tree(d_desc);
            max_blindex = build_bl_tree();
            opt_lenb = (opt_len + 3 + 7) >>> 3;
            static_lenb = (static_len + 3 + 7) >>> 3;
            if (static_lenb <= opt_lenb) opt_lenb = static_lenb;
        }
        else
        {
            opt_lenb = static_lenb = stored_len + 5;
        }

        if (stored_len + 4 <= opt_lenb && buf != -1)
        {
            _tr_stored_block(buf, stored_len, last);
        }
        else if (strategy == Z_FIXED || static_lenb == opt_lenb)
        {
            send_bits((STATIC_TREES << 1) + (last ? 1 : 0), 3);
            compress_block(static_ltree, static_dtree);
        }
        else
        {
            send_bits((DYN_TREES << 1) + (last ? 1 : 0), 3);
            send_all_trees(l_desc.max_code + 1, d_desc.max_code + 1, max_blindex + 1);
            compress_block(dyn_ltree, dyn_dtree);
        }
        init_block();
        if (last) bi_windup();
    }

    private bool _tr_tally(int dist, int lc)
    {
        pending_buf[d_buf + last_lit * 2] = (byte)(dist >>> 8);
        pending_buf[d_buf + last_lit * 2 + 1] = (byte)dist;
        pending_buf[l_buf + last_lit] = (byte)lc;
        last_lit++;
        if (dist == 0)
        {
            dyn_ltree[lc * 2]++;
        }
        else
        {
            matches++;
            dist--;
            dyn_ltree[(_length_code[lc] + LITERALS + 1) * 2]++;
            dyn_dtree[d_code(dist) * 2]++;
        }
        return last_lit == lit_bufsize - 1;
    }
}
