using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

using Xunit;
using Freenet.Support.Api;
using FilterStatus = Freenet.Client.Filter.ContentFilter.FilterStatus;

namespace Freenet.Client.Filter.Tests;

public class M3UFilterTest {
    protected static string[][] testPlaylists = {
        new[] { "./m3u/safe.m3u", "./m3u/safe_madesafe.m3u" },
        new[] { "./m3u/unsafe.m3u", "./m3u/unsafe_madesafe.m3u" },
    };

    private const string SCHEME_HOST_PORT = "http://localhost:8888";
    private const string BASE_KEY = "USK@0I8gctpUE32CM0iQhXaYpCMvtPPGfT4pjXm01oid5Zc,3dAcn4fX2LyxO6uCnWFTx-2HKZ89uruurcKwLSCxbZ4,AQACAAE/FakeM3UHostingFreesite/23/";
    private static readonly string BASE_URI = '/' + BASE_KEY;

    [Fact]
    public void TestSuiteTest() {
        M3UFilter filter = new M3UFilter();

        foreach (string[] test in testPlaylists) {
            string original = test[0];
            string correct = test[1];
            IBucket ibo;
            IBucket ibprocessed = new ArrayBucket();
            ArrayBucket ibc;
            ibo = ResourceFileUtil.ResourceToBucket(original);
            ibc = ResourceFileUtil.ResourceToBucket(correct);

            try {
                filter.ReadFilter(ibo.GetInputStream(), ibprocessed.GetOutputStream(), "UTF-8", null,
                    SCHEME_HOST_PORT, new GenericReadFilterCallback(new JavaURI(BASE_URI), null, null, null));
                string result = ibprocessed.ToString();

                Assert.Equal(BucketToString(ibc), result);
            } catch (DataFilterException) {
                Assert.Fail("Filtering " + original + " failed");
            } catch (URISyntaxException) {
                Assert.Fail("Creating URI from BASE_URI " + BASE_URI + " failed");
            }
        }
    }

    protected string BucketToString(ArrayBucket bucket) {
        return Encoding.UTF8.GetString(bucket.ToByteArray());
    }

}
