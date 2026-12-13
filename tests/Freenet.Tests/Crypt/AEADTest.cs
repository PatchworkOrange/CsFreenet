using Freenet.Compat;
using Freenet.Support;
using Freenet.Support.Api;
using Freenet.Support.IO;
using Xunit;
using static Freenet.Tests.JUnit;

#pragma warning disable CS0618

namespace Freenet.Crypt.Tests;

/// <summary>
/// Known-answer tests for the OCB port. With a nonce shorter than 16 bytes and a 128-bit tag,
/// BouncyCastle 1.49's OCB formats the nonce exactly as RFC 7253 does, so these vectors were
/// produced with an independent RFC 7253 implementation (pycryptodome). They check the whole
/// OCB core (offsets, L table, checksum, hash of associated data, final partial block).
/// </summary>
public class OCBBlockCipher_v149Test
{
    private static readonly string[][] VECTORS =
    [
        ["a54dca182530bb1d6d132cded6237b2e", "d91e3f721fcb1971174494d6493c9d", "", "", "933a3ee826dd0814091a33693ac9fa6c"],
        ["5c3460be31201e69fedaa0eee8b9997f", "5c7c2999fdafe593253cd654af4dfa", "d71427a0aeb3fee9232f8af2211f9ee491c5b10b", "", "699eae2fcd20aa0ef01f5e61a926c90f"],
        ["ecb5563bfc1e6f93427ecbc8fe2955e5", "cd8e46dc8ed4b7c2764d2a5a4d7677", "", "06", "1467271a6da16111a826e687333159eb1a"],
        ["f85d8690024ad6bda3401be9c8cbccc9", "35f6cd1f61226ae15338ae1a34004d", "ba0d246ac04c81b1baf23e3bf9eef5f79f2b4934", "33", "2507c52ea34e1b12be74020e15c835db52"],
        ["af87f5520b69b94b0d982e85bb55b672", "a872637acd7466fcb60e0e8ff18463", "", "b0e4b2ba29703474f064ac68f700f5", "b3487263c612c70c3d6f89d352bda80f789c02bf4554fde4407e5cc8e24f48"],
        ["b02b3dc666f45bdeaa2ccaedcd2b5157", "410e4dee4af2b34f430a073447de63", "4d09e15d024c5848f23d1fa6f7361d7f618d1532", "6c0e806c957ba684d6431fb5ead742", "53c94a9da9a9139a057c960bb39d1d7d2c7872331ee14ab1384b69afcfc38e"],
        ["e70e20e2a6668de7f47e8467e546d53e", "c8e2a1257bdb256c9b3e4fbb498146", "", "ef7030cbf9537252dcceadd764b6a32f", "62e1f8000b2d6af0cd7aa0960d4a4dd1f1c70a8122cd91afee5a26280557f9f0"],
        ["bb09adeae109c4a997203975352b878b", "145c8a42d884cf4cfda72d8e1d5dd9", "167a385286195c679f9c6994e45b8ab109801207", "2589082d852a7122873ee805add58942", "6a7c753021107f409c50c6237524dff012db9ca9cb16d7bb3fc8df1df92e97a0"],
        ["0961f37de436ddfdc99d6e75af6547cf", "b11b42072482dc531c2bc3907c9617", "", "eb5e5089e40186baa8a57d119e6fb65d00", "54d71221b0ce6dcf1da2cc65aced78fd879b16d738e21d3f1590495a6bd941fa1f"],
        ["abc32af38e667f022e872d49cc15c90b", "999b772b4fc7a6fd4c914a16db4708", "2f21f2812687786976ebfcc327f5931765274ba9", "752b0f1544b835c0e719097dfa8701e923", "1db7f1aa35640cdbea8ebc34057ad98873c00b2cdfb3e721a6acae10b8ea025404"],
        ["829b4406f61ff889326ffa9492edeeee", "3c669f2bf20894ea27e689c66b6b26", "", "2e4886b8438f39ba76fef8c90c5101fbe6cf9a48d5b0c0a13da900a6adcb3d6406", "50ec7cd43a4cf744913ee79a9f32ab38ceabbdf14b8e5e9ec6e2bf9e7ed39c19c6a11e7618b8308e18a51773e0e78058ac"],
        ["9481be21c9c727b8db8c188f341a924c", "7f88dfa161bfdb0ecc682919d2e646", "af2ea37abc84670ad3c4d36bc08aad1fff8eb840", "92f8194157f1d4af90988285cf7a9af7c93d5552266afe70e7aae6da47627c2e59", "65e0ed549bc438497a308f3644520262e030f4f21d13e0f99336eb8c945dee886092fe5986019c669ef4e73b23ec84744b"],
        ["6e2f8a7fc4cce4dd9f0b4110d9f2fa00", "25c8efe57f37724f4d37ea2b140040", "", "77139b4180df3932249962c6857200059aeb8ea17cf3787e0ed29d1c0b63ffd7298374d9bd74fc11add7b9ca6503952269fd669f6376ee71879737fd5f72f8d51c4ac91b6d0c48d41a1e5ec9e6a0392854a8615eef109fc1bfa9e2563701288f29b3d73f", "2b74e126039a79ed5dd7f3ee76b50f81c30733bbe87779239566bca5cabffc2bdfc3b62473148e13eb80bfb9dd52fc598de4a37dbcf76499fdaaa5bb3d5b599647ffcef380f6aa69fd3b09db70d5987803fd0066822920d74f954cb73a8121fd6f769a8b3e85b1563defd205583458c7ab869f2b"],
        ["6ac2b69edd2c19f264bee462a5baf20f", "d27ecf14c011ed201f836320adb98b", "36b36f13bcae48166882136805a7d1be5e9f2768", "ab1686a28d9801210c7736f3eec580dcfc43fe5d049b4d78a7a3ebb92865c8517ed02111f6a652da3524872b6a31d7ffe4587744d5eb783e96968f89be828565e07e5f7d784e9060a721ca807d7633ed123402f376e5bf1496773d19616326be5be58503", "2564dedbd7b47eb016a6413c6f45ae0fd0f3d79d3eb215b904f085a91abac22b8eec3d308a78369024c3134ce728392dc48a40d0f6cb4bc9c4076a36015bee27cf86025e644379f32d39cc7db4a4396964b7e8a41dd8e174885934f6f43e48ffc5d78bfbb63fbfd4857da0ee44cd0d981a19db5a"],
        ["10fdf720d033ca4f2e53cb8ad1919dd51a9fb6d4d509ba64", "c8cf6803de50d83a2ecfbaeb534207", "", "", "63c995b2e058ccba2052a613ac437a24"],
        ["1a48cb2dbd574ab29152572237c4fb659a4016f7a11bc62c", "5271cf64f25d6f15cc50c4b73f4c7e", "621513a53cc7e99cd79d7fd9c7bce4e05b0b01fa", "", "254df17f276601722f2ce02cdf99717e"],
        ["ee78e4ea5bf2cc362241b7dcbb2ee21414422aa0281bc145", "0d21386343fb93547121b38151a58c", "", "e9", "8dc09cfef947f6f18637482ba20363add2"],
        ["4982f56a8679a3be12655dce528ea7c056873a18b8e73581", "c9be87c0bc4ab8a929e2755a189781", "a00011714c94ddd5ba1843fa74170b1b01b59b36", "9e", "204d60aab7f5221c96e0f1b008405df6b8"],
        ["b672d39a4468bbf35144077c4ce631204a8acd87051cb3e3", "fc7f5400161f0ccf5f79511d350664", "", "48d366d4599e209918f403c0dfee29", "c734db347eab7d9518d5f035165673028e6c45df2fd7f818c4d9d89123e292"],
        ["e75973358576133fab861a88df87976f2b075685786751a7", "62c7a87ac2f0f1030ddf779d6cc827", "1721ba6621c4367e69683911112c93f433433268", "574a100d393652b0480e0f15461522", "6e34fc27bc6138462559c5f15552df5b6902d1f5a5afc2027452d989213bdf"],
        ["96a3acd8850ab3839018bca4f3930fd30fdf32b1f0186e2e", "9357df0067931b02b2fb30fb5efdb1", "", "8551916d76ff543829fb35a7b630cdca", "0da948cab14e46a26ac5902c9899f70f0690546c800fa6d1d1289f09f56c5dbc"],
        ["2cd80cbe699b86db57c277eb4011b2a74fe6a556ede08376", "40abec7962889a4f4f7ea7b25278a7", "8f69c6ed1106ccdf7197ed0b4883cf027cdcd775", "608434543464c44d4b9a98de8c643736", "08c4c214080535b0b67afda84a70748f11d2c94d4a180cb68a570e20e7dbdd5b"],
        ["755c3fe8dda08532d67ccc5080d8f7e90ad15da705c7fa36", "13806f5266b233e968f308bdafd2e9", "", "6b5ec83eb61c818cc3cc1f0626d6d7b487", "9e8157f94d6271774d5678c75e65bfe3c7fa75907458178d50550188a506fcd79a"],
        ["37729bcd70c8ec6c54422362f0734ab4d3ef9640f0b57588", "c081da5ff6018fb77d9aa4f5f8db2b", "775fe7b14e6ace552e9865fd6d28e03b3c87d677", "b94e9bc51d2ba647b007056b2496803349", "2278c9110414ba32a2c74ed1efeb063e7a5884a2306b18e98b5ef73f230f1ecdfe"],
        ["47f2fc1df7ef49fb7eff540352a4effe97eebfdad6265cb8", "0e0a17a930f7f849116dd440ad30bb", "", "aef26b91deafd8801a9495b5fcceaa8bb068fc3ca962a299412c14cccf19cc9937", "b65121a615e3466991e6333cf249552191426eae84dc5f8e26951f90959161610dd23e0a636fb67824bce4ec33c0372ddc"],
        ["031761f31ec04b2a6c14ea59335c12d73306bc479e849a5e", "d711a30adc1bfe143cd7cfe42207c6", "051f0728c79f9f54f91ea1bce0f0554a3bb953d5", "4ff3d3342af16c4d07da02043e2d6f3e42f1098d7ce65f19bb4a2b96ffeb821a10", "4bff1812520f23cbd8fe0f1d55e3fc4db18797a65c7d13b4840948ca8a016673c54bc360a2f6ecaa70308aba4b549296fe"],
        ["f4c5e78baa958f1faa074d9edb7ec0c6c077e79100a48689", "d8501593484b8cffb12bf8c366779e", "", "1dcaee698204c5eb2cb52077cb84a4f467606c622f5c94b9b7ce4c7e16fcbf36beed294fa10fb08f0a301168f86d858fda31e4438213ad665cc12a0e1a11bdeaf920cb3d2e83a3772dc95de551bd7871581383b41e0e1884f71c334aa2026598e135f1a5", "cbad8f344ce5b5a58e9b2ec0010c046a5401a876df866efc822587d15b951902cfa6f70b34d13082f5177d25f468377f42e4140a4e837180a937df04380c0de8379ca853b4a46a6b12251d6d34f4906bc9334bd4e78aff10a25f89fa02f1aa3af8388df32f6988a1813a550f6b8eb93649dfd810"],
        ["be83c73fbff6c256e17a4906ef6312507027bf47e431c50b", "26e7ada577f43bbb49a9711d5ce74a", "9537fde40d440a7c2d725d55349f800f09316385", "e04c88d6d27e4f0d8a97ab5585fb37a2e9f73a4e1d6cf4923d8367badd857a7931c794d4531d964908e2ae47e200925fb8de14d16f8d5c465c755964282cfd8c596946629d670521d01cb1ab90fc2e07d1f444887f5fbb1253be02b6e4243db67da4c31f", "0ebc26cc94f7d23a2b7a94e048a7f7a820239e0a65b7cc50df0672d3a5520ce63acc5f91c247471635c8243418e044c1af3244589567b03b8bae001e0b05106d39624959be10675b75cb75db32cc2b61c6c47fc4d93a341e00f8b825f15f29ac11753bd22b0597c9a13783cc5b2ab7bffd47231d"],
        ["09ed7ae334b3305b178b3feefc8f383e3ecf4674744beccb5409c7d712ca1ab9", "adcd7babdfa4cd1ba64bb47fd805ba", "", "", "64b75082fb196e05148bd88468426415"],
        ["375f23a6dd660a7347d7cbe8171411888b1233803e06de791493399cb1553d1e", "892bee4be13f4396d0938c7c2c93e8", "71c567bbeb9bf4f09e0f7caa7160c4ca06b4537a", "", "5ba7c065adc5a1ffb6ce4f81310c4218"],
        ["a5a6fb8a916e971d0b5122b2e11fc6e1b537734fd5acb447678d30f38941d334", "02d23cfecb4cd58f38c2e7ea93b495", "", "b4", "b5066da9f67a5bbf4e0fd4ef7b0634941b"],
        ["c8c4a403ffc2e3995e9b4adfc1762da9a57ca668da050d1883fe999fdfdcc7ed", "b714b3e705227532d1bfcd4e60d7f9", "e1af2f57b9a2bb269f593896afd750946a60d35d", "cd", "eaf1a03e0fdd3cbc8d85f6425c5f6576e5"],
        ["1e36b415d205019d029bcb32070f6459fe884965d23e4a50360e332657fbefdc", "1f06a54979b58d5610883220b262e6", "", "c50a1b70ca16e11b7a7f72165158a1", "797fb4f94b056de41fa9ee0694970ab716bc9a34d12d9408040cd54f0a0c0e"],
        ["03e99bd681fd227cc771d39eccf80b7c2c5857b7c25f0394cab93aabc5abce21", "3fd8b37dc661ef91b079df118e0cae", "c06a98f36874e74385e1bc7ece6c403e2e8ac50e", "4f7b422f648a41e2ef7a51bcb46ecf", "225004c3d79d43e31fe384864526db1cc323564527de5932d5eeb471617c9e"],
        ["4a9f07c72c5a76a4603722b99862219f2d739340cc90b6ceed438d5a0fbbb3d3", "0cec7fcdb4325d953a8a7014cf1452", "", "dc659b4fc2149f5b74fe82deb2003992", "21eb7c4798f077b13fdc15a5029512fbc004d472648005f44dd8b42c8b1b8dae"],
        ["15187d3813a36bb02cd5c9718f2eb2d9e2aee71b69db41fa601685595378857f", "1e56b7b1d22f679f4645f9f7797b03", "9406b8f969161e8f9b64389ee53952a6e3efb994", "e344b39944487baa3cd9564feccf693a", "5b0731053f8fd14c9d67972a2a5b7e10be06fcbc5a5a3e9df14528d09e3b2df3"],
        ["56241705eff82aa98737fadefa61a404b72e92807d28460e0cca4a97bc5f5634", "9ea7c25eb6a375bc45bd817a1d1536", "", "ce196efdd8ff50992948745346e2cd2d14", "e0deaf6f085bcaa59e62b1b2c967f05f4767d7a667975251d03e477542860e0596"],
        ["e1f5616fbe0110d94991241cd7ad20e0045a54c19702e2b264f02ba5ebdb4fcd", "291ea998d7bcf64699af0e6071e52b", "80fa74ea733929d025e1443a34ebc85762f32f46", "4bbed5b87be1ca853a745c673971813060", "286bbe13501d17b4a6bfaffcb97264265736528659fbeff84748c03940bd14d308"],
        ["bf1dcf7918be15076deb993d45da2c673ab556bbae05823e7abeb6fa16b433b6", "a739117c82b562e40ae13a0af93825", "", "845e4c94c2498089e3070caf4df9f71012265dc8f351e5c97526b8a86e9f43166c", "e01c1e706e0df0b2aa509c1cc55f898ca6aea199313ede35f45fa9d1cb3bb721c15b4e76c663982f80f9777db210c8f9ca"],
        ["56b8efa9efc6b5a003abf7aa740a7feb174a498bc48b2086b647113066da32b9", "907948249baeb97db3cfab1eaca5f6", "8d830b5489790a6f18cce5669032647b1d421828", "bc7c78b24d456903e8cfe4ca9a5621499a9d81ae2561285b9bb4efb6db22f8a359", "b0e05c5281a63ce206ff10b86b094d8e25e5b19c7ba51c950689a7fad0baa936e4a9908c2c66da8aea79539c545b2873d9"],
        ["25ae4502608a07a50e6ca4a70df8cfac591dd4172cabfdcc83ed060da2a01cd4", "a8502f094f6b492eb7b9d8b04ea975", "", "84f4109ee88eb98c438104f333b94d74cd2e0e443e1e685d84bb4c5a520eb37ce2ff6db0c7eb6ca50d370721cdb31e74c0d1c0720f800a86de7b76b568a6d98e98ff6e50f4884599902da902f87f52a3e76c1a6bb817e05dde47980c394d04449a4db431", "24293c3074c2bfeb66351b564b7b199034728a3ee7171909f21d5d68eba7b611434077960fe83d40a9dfc08404ae3a220cba5532fb7c4acd518592256f863c471bd91910878ca42b69a9876e82728073252eed1e5b6352b09ff07408174a528e555effea0740871536511829e808faf552a695e9"],
        ["56edcb2ed4adcbab10786707134576dc350a18a221383df945db015b724b39b5", "fe27b26e72258b5a07878923166418", "81096600841d5b9c8ca5827b87e02efc2d6741d8", "d0b98805a615e890a9d289ccd8a2d6c44dc6c5d149027a82c17b653b2c1119cfa6e2a1e900f2f0afc278c1b520c988a424728786f2b2f4714821ba6856bb7a584eeb5a16a4c3b9db3ed14e80c034bab69ae72d8cca94e439e6f4594c0342bbfa79bdaec3", "c9c85511dbf1b149c829ea57e72a1b9ccc02502a7b9affed92c371411a55285b74ef8191b3b050a3f81bfa717afda299f62191f2de21fa9593c2e57efc7e4f0d2f261e9aaf983c09c192543657441d07caf3861aa6be38525247d9a771712aa8cf56a494b90dc701bc927d5d2db4488754f8ee90"],    ];

    [Fact]
    public void TestAgainstRfc7253()
    {
        foreach (var v in VECTORS)
        {
            byte[] key = HexUtil.HexToBytes(v[0]), nonce = HexUtil.HexToBytes(v[1]), aad = HexUtil.HexToBytes(v[2]);
            byte[] pt = HexUtil.HexToBytes(v[3]), expected = HexUtil.HexToBytes(v[4]);

            var enc = new OCBBlockCipher_v149(BlockCiphers.Aes(), BlockCiphers.Aes());
            enc.Init(true, key, 128, nonce, aad.Length > 0 ? aad : null);
            var ct = new byte[enc.GetOutputSize(pt.Length)];
            int n = enc.ProcessBytes(pt, 0, pt.Length, ct, 0);
            n += enc.DoFinal(ct, n);
            assertEquals(expected.Length, n);
            assertArrayEquals(expected, ct);

            var dec = new OCBBlockCipher_v149(BlockCiphers.Aes(), BlockCiphers.Aes());
            dec.Init(false, key, 128, nonce, aad.Length > 0 ? aad : null);
            var back = new byte[dec.GetOutputSize(ct.Length)];
            int m = dec.ProcessBytes(ct, 0, ct.Length, back, 0);
            m += dec.DoFinal(back, m);
            assertEquals(pt.Length, m);
            assertArrayEquals(pt, back);

            if (ct.Length > 0)
            {
                ct[0] ^= 1;
                var dec2 = new OCBBlockCipher_v149(BlockCiphers.Aes(), BlockCiphers.Aes());
                dec2.Init(false, key, 128, nonce, aad.Length > 0 ? aad : null);
                var tmp = new byte[ct.Length];
                int k = dec2.ProcessBytes(ct, 0, ct.Length, tmp, 0);
                Assert.Throws<InvalidCipherTextException>(() => dec2.DoFinal(tmp, k));
            }
        }
    }

    /// <summary>FIPS-197 appendix C.1 through the block cipher used by the AEAD streams (BlockCiphersTest checked JCE against BouncyCastle).</summary>
    [Fact]
    public void TestAesBlockCipher()
    {
        var aes = BlockCiphers.Aes();
        aes.Init(true, HexUtil.HexToBytes("000102030405060708090a0b0c0d0e0f"));
        assertEquals("AES", aes.GetAlgorithmName());
        assertEquals(16, aes.GetBlockSize());
        var block = HexUtil.HexToBytes("00112233445566778899aabbccddeeff");
        assertEquals(16, aes.ProcessBlock(block, 0, block, 0));
        assertArrayEquals(HexUtil.HexToBytes("69c4e0d86a7b0430d8cdb78070b4c55a"), block);
    }
}

/// <summary>Converted from freenet.crypt.AEADStreamsTest.</summary>
public class AEADStreamsTest
{
    [Fact]
    public void TestSuccessfulRoundTrip()
    {
        var random = new JavaRandom(unchecked((int)0x96231307));
        for (int i = 0; i < 10; i++)
        {
            var input = new ArrayBucket();
            BucketTools.Fill(input, random, 65536);
            CheckSuccessfulRoundTrip(16, random, input, new ArrayBucket(), new ArrayBucket());
            CheckSuccessfulRoundTrip(24, random, input, new ArrayBucket(), new ArrayBucket());
            CheckSuccessfulRoundTrip(32, random, input, new ArrayBucket(), new ArrayBucket());
        }
    }

    [Fact]
    public void TestCorruptedRoundTrip()
    {
        var random = new JavaRandom(unchecked((int)0x96231307)); // Same seed as first test, intentionally.
        for (int i = 0; i < 10; i++)
        {
            var input = new ArrayBucket();
            BucketTools.Fill(input, random, 65536);
            CheckFailedCorruptedRoundTrip(16, random, input, new ArrayBucket(), new ArrayBucket());
            CheckFailedCorruptedRoundTrip(24, random, input, new ArrayBucket(), new ArrayBucket());
            CheckFailedCorruptedRoundTrip(32, random, input, new ArrayBucket(), new ArrayBucket());
        }
    }

    [Fact]
    public void TestTruncatedReadsWritesRoundTrip()
    {
        var random = new JavaRandom(0x49ee92f5);
        var input = new ArrayBucket();
        BucketTools.Fill(input, random, 512 * 1024);
        CheckSuccessfulRoundTripRandomSplits(16, random, input, new ArrayBucket(), new ArrayBucket());
        CheckSuccessfulRoundTripRandomSplits(24, random, input, new ArrayBucket(), new ArrayBucket());
        CheckSuccessfulRoundTripRandomSplits(32, random, input, new ArrayBucket(), new ArrayBucket());
    }

    public void CheckSuccessfulRoundTrip(int keysize, JavaRandom random, IBucket input, IBucket output, IBucket decoded)
    {
        var key = new byte[keysize];
        random.NextBytes(key);
        Stream os = output.GetOutputStream();
        AEADOutputStream cos = AEADOutputStream.InnerCreateAES(os, key, random);
        BucketTools.CopyTo(input, cos, -1);
        cos.Close();
        assertTrue(output.Size() > input.Size());
        Stream @is = output.GetInputStream();
        AEADInputStream cis = AEADInputStream.CreateAES(@is, key);
        BucketTools.CopyFrom(decoded, cis, -1);
        assertEquals(decoded.Size(), input.Size());
        assertTrue(BucketTools.EqualBuckets(decoded, input));
    }

    public void CheckFailedCorruptedRoundTrip(int keysize, JavaRandom random, IBucket input, IBucket output, IBucket decoded)
    {
        var key = new byte[keysize];
        random.NextBytes(key);
        Stream os = output.GetOutputStream();
        var kos = new CorruptingOutputStream(os, 16L, input.Size() + 16, 10, random);
        AEADOutputStream cos = AEADOutputStream.InnerCreateAES(kos, key, random);
        BucketTools.CopyTo(input, cos, -1);
        cos.Close();
        assertTrue(output.Size() > input.Size());
        Stream @is = output.GetInputStream();
        AEADInputStream cis = AEADInputStream.CreateAES(@is, key);
        try
        {
            BucketTools.CopyFrom(decoded, cis, -1);
            cis.Close();
            fail("Checksum error should have been seen");
        }
        catch (AEADVerificationFailedException)
        {
        }
        assertEquals(decoded.Size(), input.Size());
        assertFalse(BucketTools.EqualBuckets(decoded, input));
    }

    public void CheckSuccessfulRoundTripRandomSplits(int keysize, JavaRandom random, IBucket input, IBucket output, IBucket decoded)
    {
        var key = new byte[keysize];
        random.NextBytes(key);
        Stream os = output.GetOutputStream();
        AEADOutputStream cos = AEADOutputStream.InnerCreateAES(os, key, random);
        BucketTools.CopyTo(input, new RandomShortWriteOutputStream(cos, random), -1);
        cos.Close();
        assertTrue(output.Size() > input.Size());
        Stream @is = output.GetInputStream();
        AEADInputStream cis = AEADInputStream.CreateAES(@is, key);
        BucketTools.CopyFrom(decoded, new RandomShortReadInputStream(cis, random), -1);
        assertEquals(decoded.Size(), input.Size());
        assertTrue(BucketTools.EqualBuckets(decoded, input));
    }

    [Fact]
    public void TestCloseEarly()
    {
        var input = new ArrayBucket();
        BucketTools.Fill(input, 2048);
        int keysize = 16;
        var random = new JavaRandom(0x47f6709f);
        var key = new byte[keysize];
        random.NextBytes(key);
        IBucket output = new ArrayBucket();
        Stream os = output.GetOutputStream();
        AEADOutputStream cos = AEADOutputStream.InnerCreateAES(os, key, random);
        BucketTools.CopyTo(input, cos, 2048);
        cos.Close();
        Stream @is = output.GetInputStream();
        AEADInputStream cis = AEADInputStream.CreateAES(@is, key);
        var first1KReadEncrypted = new byte[1024];
        new DataInputStream(cis, leaveOpen: true).ReadFully(first1KReadEncrypted);
        var first1KReadOriginal = new byte[1024];
        new DataInputStream(input.GetInputStream()).ReadFully(first1KReadOriginal);
        assertArrayEquals(first1KReadOriginal, first1KReadEncrypted);
        cis.Close();
    }

    [Fact]
    public void TestGarbageAfterClose()
    {
        var input = new ArrayBucket();
        BucketTools.Fill(input, 1024);
        int keysize = 16;
        var random = new JavaRandom(0x47f6709f);
        var key = new byte[keysize];
        random.NextBytes(key);
        IBucket output = new ArrayBucket();
        Stream os = output.GetOutputStream();
        AEADOutputStream cos = AEADOutputStream.InnerCreateAES(new NoCloseProxyOutputStream(os), key, random);
        BucketTools.CopyTo(input, cos, -1);
        cos.Close();
        FileUtil.Fill(os, 1024);
        os.Close();
        Stream @is = output.GetInputStream();
        AEADInputStream cis = AEADInputStream.CreateAES(@is, key);
        var first1KReadEncrypted = new byte[1024];
        new DataInputStream(cis, leaveOpen: true).ReadFully(first1KReadEncrypted);
        var first1KReadOriginal = new byte[1024];
        new DataInputStream(input.GetInputStream()).ReadFully(first1KReadOriginal);
        assertArrayEquals(first1KReadOriginal, first1KReadEncrypted);
        try
        {
            cis.Close();
            fail("Hash should be bogus due to garbage data at end");
        }
        catch (AEADVerificationFailedException)
        {
        }
    }
}

/// <summary>Converted from freenet.crypt.AEADBucketTest.</summary>
public class AEADBucketTest
{
    [Fact]
    public void TestCopyBucketNotDivisibleBy16() => CheckCopyBucketNotDivisibleBy16(902);

    public void CheckCopyBucketNotDivisibleBy16(long length)
    {
        var underlying = new ArrayBucket();
        var key = new byte[16];
        var encryptedBucket = new AEADCryptBucket(underlying, key);
        BucketTools.Fill(encryptedBucket, length);
        assertEquals(length + AEADCryptBucket.OVERHEAD, underlying.Size());
        assertEquals(length, encryptedBucket.Size());
        var copyTo = new ArrayBucket();
        BucketTools.Copy(encryptedBucket, copyTo);
        assertEquals(length, encryptedBucket.Size());
        assertEquals(length, copyTo.Size());
        assertTrue(BucketTools.EqualBuckets(encryptedBucket, copyTo));
    }

    [Fact]
    public void TestStoreToRestore()
    {
        var dir = Directory.CreateTempSubdirectory("aead").FullName;
        try
        {
            var key = new byte[32];
            new JavaRandom(5).NextBytes(key);
            var b = new AEADCryptBucket(new FileBucket(Path.Combine(dir, "x"), false, false, false, false), key);
            using (var os = b.GetOutputStream()) os.Write(new byte[100], 0, 100);
            var ms = new MemoryStream();
            var dos = new DataOutputStream(ms);
            b.StoreTo(dos);
            dos.Flush();
            var r = BucketTools.RestoreFrom(new DataInputStream(new MemoryStream(ms.ToArray())), null, null, null);
            assertEquals(100, r.Size());
            assertArrayEquals(new byte[100], BucketTools.ToByteArray(r));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}

/// <summary>Flips one random bit in each of 'errors' random bytes in [from, to). Converted from freenet.crypt.CorruptingOutputStream.</summary>
internal class CorruptingOutputStream : Stream
{
    private readonly Stream os;
    private readonly long[] killBytes;
    private int ptr;
    private long ctr;
    private readonly JavaRandom random;

    public CorruptingOutputStream(Stream os, long from, long to, int errors, JavaRandom random)
    {
        this.os = os;
        this.random = random;
        var toKill = new SortedSet<long>();
        for (int i = 0; i < errors; i++)
        {
            long offset = from + NextLong(random, to - from);
            if (!toKill.Add(offset)) i--;
        }
        killBytes = toKill.ToArray();
    }

    public override void WriteByte(byte value)
    {
        int b = value;
        if (ptr < killBytes.Length && ctr++ == killBytes[ptr])
        {
            b ^= 1 << random.NextInt(7);
            ptr++;
        }
        os.WriteByte((byte)b);
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        for (int i = 0; i < count; i++) WriteByte(buffer[offset + i]);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) os.Dispose();
        base.Dispose(disposing);
    }

    public static long NextLong(JavaRandom random, long range)
    {
        long maxFair = (long.MaxValue / range) * range;
        while (true)
        {
            long r = random.NextLong();
            if (r < 0) r = -r;
            if (r == long.MinValue) continue; // Wierd case!
            if (r > maxFair) continue;
            return r % range;
        }
    }

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() => os.Flush();
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}

/// <summary>Converted from freenet.crypt.RandomShortReadInputStream.</summary>
public class RandomShortReadInputStream : FilterInputStream
{
    private readonly JavaRandom random;

    internal RandomShortReadInputStream(Stream @is, JavaRandom random) : base(@is)
    {
        this.random = random;
    }

    public override int Read(byte[] buf, int offset, int length)
    {
        if (length > 3 && random.NextBoolean())
        {
            if (length > 16 && random.NextBoolean()) length = random.NextInt(15) + 1;
            else length = random.NextInt(length - 1) + 1;
        }
        return @in.Read(buf, offset, length);
    }
}

/// <summary>Converted from freenet.crypt.RandomShortWriteOutputStream.</summary>
public class RandomShortWriteOutputStream : FilterOutputStream
{
    private readonly JavaRandom random;

    public RandomShortWriteOutputStream(Stream os, JavaRandom random) : base(os)
    {
        this.random = random;
    }

    public override void Write(byte[] buf, int offset, int length)
    {
        if (length > 2 && random.NextBoolean())
        {
            int split = random.NextInt(length);
            @out.Write(buf, offset, split);
            @out.Write(buf, offset + split, length - split);
        }
        else
        {
            @out.Write(buf, offset, length);
        }
    }
}
