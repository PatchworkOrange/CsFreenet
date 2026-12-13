import re, sys
src = open(sys.argv[1]).read().replace('\r','')
# strip header up to class
body = src[src.index('public class DMT {')+len('public class DMT {'):]
body = body[:body.rindex('}')]

types = {'Long':'long','Integer':'int','Short':'short','Byte':'byte','Boolean':'bool','Double':'double','Float':'float',
         'String':'string','ShortBuffer':'ShortBuffer','Buffer':'Buffer','BitArray':'BitArray','Peer':'Peer',
         'Key':'Key','NodeCHK':'NodeCHK','NodeSSK':'NodeSSK','float[]':'float[]','double[]':'double[]'}

# MessageType definitions:  new MessageType(ARGS) {{ BODY }};   or  { \n { BODY } \n };
def conv_mt(m):
    args = m.group(1); inner = m.group(2)
    inner = re.sub(r'addField\(([^,]+),\s*([A-Za-z\[\]]+)\.class\)', lambda mm: 't.AddField(%s, typeof(%s))' % (mm.group(1).strip(), types[mm.group(2)]), inner)
    inner = inner.replace('addRoutedToNodeMessageFields()', 't.AddRoutedToNodeMessageFields()')
    return 'new MessageType(%s).With(t => {%s})' % (args, inner)

# double-brace forms
body = re.sub(r'new MessageType\(((?:[^(){}]|\([^()]*\))*?)\)\s*\{\s*\{(.*?)\}\s*\};', lambda m: conv_mt(m)+';', body, flags=re.S)

# declarations
body = re.sub(r'public (?:static final|final static) MessageType', 'public static readonly MessageType', body)
body = re.sub(r'public static final String (\w+)\s*=', r'public const string \1 =', body)
body = re.sub(r'public (?:static final|final static) short (\w+)\s*=', r'public const short \1 =', body)
body = re.sub(r'public (?:static final|final static) int (\w+)\s*=', r'public const int \1 =', body)
body = re.sub(r'public (?:static final|final static) long (\w+)\s*=', r'public const long \1 =', body)
body = re.sub(r'\bstatic final int (\w+)\s*=', r'internal const int \1 =', body)
body = re.sub(r'\bstatic final byte (\w+)\s*=', r'internal const byte \1 =', body)

# methods: public static [final] RET createX(  -> PascalCase
def pascal(n): return n[0].upper()+n[1:]
body = re.sub(r'public static (?:final )?(\w+(?:\[\])?) (\w+)\(', lambda m: 'public static %s %s(' % (m.group(1), pascal(m.group(2))), body)
# calls to create*/get*/is* methods defined in DMT
names = set(re.findall(r'public static \w+(?:\[\])? (\w+)\(', body))
for n in sorted(names, key=len, reverse=True):
    lower = n[0].lower()+n[1:]
    body = re.sub(r'(?<![\w.])'+re.escape(lower)+r'\(', n+'(', body)

# Message API
for a,b in [('msg.set(','msg.Set('),('m.set(','m.Set('),('.boostPriority()','.BoostPriority()'),('.setRoutedToNodeFields(','.SetRoutedToNodeFields('),
            ('.getSubMessage(','.GetSubMessage('),('.getBoolean(','.GetBoolean('),('.getSpec()','.GetSpec()'),('.addSubMessage(','.AddSubMessage('),
            ('Fields.doublesToBytes','Fields.DoublesToBytes'),('Math.min','Math.Min'),('Math.max','Math.Max'),('pubkey.asBytes()','pubkey.AsBytes()'),
            ('.getCode()','.code'),('BitArray.serializedLength','BitArray.SerializedLength'),('Fields.longsToBytes','Fields.LongsToBytes'),
            ('Fields.bytesToLongs','Fields.BytesToLongs'),('Fields.bytesToDoubles','Fields.BytesToDoubles')]:
    body = body.replace(a,b)
body = re.sub(r'\bString\b', 'string', body)
body = re.sub(r'\bboolean\b', 'bool', body)
body = body.replace('final ', '')
body = re.sub(r'\bType\b', 'ProbeType', body)
body = re.sub(r'\bError error\b', 'ProbeError error', body)
open(sys.argv[2],'w').write('''using Freenet.Crypt;
using Freenet.Keys;
using Freenet.Node.Probe;
using Freenet.Support;
using BitArray = Freenet.Support.BitArray;
using Buffer = Freenet.Support.Buffer;

namespace Freenet.IO.Comm;

/// <summary>
/// The message types of the Freenet node protocol, and helpers to create them. Each type's id on
/// the wire is the Java String.hashCode of its name, and fields are serialised in the order given.
/// </summary>
public static class DMT
{''' + body + '}\n')
