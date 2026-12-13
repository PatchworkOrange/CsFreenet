using Freenet.Compat;

namespace Freenet.Crypt.Ciphers;

// Rijndael (AES candidate) block cipher, 128- and 256-bit blocks, from the Cryptix reference
// implementation by Raif S. Naffah and Paulo S.L.M. Barreto. Converted from
// freenet.crypt.ciphers.Rijndael_Algorithm; byte-for-byte compatible with the Java node
// (Freenet uses the non-AES 256-bit block variant for older keys, which .NET's Aes cannot do).



internal static class Rijndael_Algorithm
{


	
	
	private static bool logMINOR;
	private static bool logDEBUG;
	
	static readonly string ALGORITHM = "Rijndael";
	static readonly double VERSION = 0.1;
	static readonly string FULL_NAME = ALGORITHM + " ver. " + VERSION;

	private static readonly string NAME = "Rijndael_Algorithm";
	private static readonly bool IN = true, OUT = false;
	
	private static readonly bool RDEBUG = false;
	
	private static readonly int debuglevel = RDEBUG ? 6 : 0;
	
	private static readonly bool TRACE = false;

	private static void Debug(string s) { /* RDEBUG is false */ }

	private static void Trace(bool @in, string s) { /* TRACE is false */ }
	



	private static readonly int BLOCK_SIZE = 16; 

	private static readonly int[] alog = new int[256];
	private static readonly int[] log = new int[256];

	private static readonly byte[] S = new byte[256];
	private static readonly byte[] Si = new byte[256];
	private static readonly int[] T1 = new int[256];
	private static readonly int[] T2 = new int[256];
	private static readonly int[] T3 = new int[256];
	private static readonly int[] T4 = new int[256];
	private static readonly int[] T5 = new int[256];
	private static readonly int[] T6 = new int[256];
	private static readonly int[] T7 = new int[256];
	private static readonly int[] T8 = new int[256];
	private static readonly int[] U1 = new int[256];
	private static readonly int[] U2 = new int[256];
	private static readonly int[] U3 = new int[256];
	private static readonly int[] U4 = new int[256];
	private static readonly byte[] rcon = new byte[30];

	private static readonly int[][][] shifts =
	[
		[[0, 0], [1, 3], [2, 2], [3, 1]],
		[[0, 0], [1, 5], [2, 4], [3, 3]],
		[[0, 0], [1, 7], [3, 5], [4, 4]],
	];

	private static readonly char[] HEX_DIGITS = {
		'0','1','2','3','4','5','6','7','8','9','A','B','C','D','E','F'
	};





	static Rijndael_Algorithm() {
		long time = Freenet.Compat.Java.CurrentTimeMillis();

		if (RDEBUG && (logMINOR)) {
			Console.WriteLine("Algorithm Name: "+FULL_NAME);
			Console.WriteLine("Electronic Codebook (ECB) Mode");
			Console.WriteLine();
		}
		int ROOT = 0x11B;
		int i, j = 0;

		
		
		
		
        GenerateLogAndAlogTables(ROOT);
        GenerateSBoxes();

		
		
		
		byte[][] G = new byte[][] {
				new byte[] {2, 1, 1, 3},
				new byte[] {3, 2, 1, 1},
				new byte[] {1, 3, 2, 1},
				new byte[] {1, 1, 3, 2}
		};
        byte[][] iG = GenerateInvertedGMatrix(G);
        GenerateTBoxes(G, iG);

		
		
		
		rcon[0] = 1;
		int r = 1;
		for (int t = 1; t < 30; ) rcon[t++] = (byte)(r = Mul(2, r));

		time = Freenet.Compat.Java.CurrentTimeMillis() - time;

		if (RDEBUG && (logDEBUG)) {
			Console.WriteLine("==========");
			Console.WriteLine();
			Console.WriteLine("Static Data");
			Console.WriteLine();
			Console.WriteLine("S[]:"); for(i=0;i<16;i++) { for(j=0;j<16;j++) Console.Write("0x"+ByteToString(S[i*16+j])+", "); Console.WriteLine();}
			Console.WriteLine();
			Console.WriteLine("Si[]:"); for(i=0;i<16;i++) { for(j=0;j<16;j++) Console.Write("0x"+ByteToString(Si[i*16+j])+", "); Console.WriteLine();}

			Console.WriteLine();
			Console.WriteLine("iG[]:"); for(i=0;i<4;i++){for(j=0;j<4;j++) Console.Write("0x"+ByteToString(iG[i][j])+", "); Console.WriteLine();}

			Console.WriteLine();
			Console.WriteLine("T1[]:"); for(i=0;i<64;i++){for(j=0;j<4;j++) Console.Write("0x"+IntToString(T1[i*4+j])+", "); Console.WriteLine();}
			Console.WriteLine();
			Console.WriteLine("T2[]:"); for(i=0;i<64;i++){for(j=0;j<4;j++) Console.Write("0x"+IntToString(T2[i*4+j])+", "); Console.WriteLine();}
			Console.WriteLine();
			Console.WriteLine("T3[]:"); for(i=0;i<64;i++){for(j=0;j<4;j++) Console.Write("0x"+IntToString(T3[i*4+j])+", "); Console.WriteLine();}
			Console.WriteLine();
			Console.WriteLine("T4[]:"); for(i=0;i<64;i++){for(j=0;j<4;j++) Console.Write("0x"+IntToString(T4[i*4+j])+", "); Console.WriteLine();}
			Console.WriteLine();
			Console.WriteLine("T5[]:"); for(i=0;i<64;i++){for(j=0;j<4;j++) Console.Write("0x"+IntToString(T5[i*4+j])+", "); Console.WriteLine();}
			Console.WriteLine();
			Console.WriteLine("T6[]:"); for(i=0;i<64;i++){for(j=0;j<4;j++) Console.Write("0x"+IntToString(T6[i*4+j])+", "); Console.WriteLine();}
			Console.WriteLine();
			Console.WriteLine("T7[]:"); for(i=0;i<64;i++){for(j=0;j<4;j++) Console.Write("0x"+IntToString(T7[i*4+j])+", "); Console.WriteLine();}
			Console.WriteLine();
			Console.WriteLine("T8[]:"); for(i=0;i<64;i++){for(j=0;j<4;j++) Console.Write("0x"+IntToString(T8[i*4+j])+", "); Console.WriteLine();}

			Console.WriteLine();
			Console.WriteLine("U1[]:"); for(i=0;i<64;i++){for(j=0;j<4;j++) Console.Write("0x"+IntToString(U1[i*4+j])+", "); Console.WriteLine();}
			Console.WriteLine();
			Console.WriteLine("U2[]:"); for(i=0;i<64;i++){for(j=0;j<4;j++) Console.Write("0x"+IntToString(U2[i*4+j])+", "); Console.WriteLine();}
			Console.WriteLine();
			Console.WriteLine("U3[]:"); for(i=0;i<64;i++){for(j=0;j<4;j++) Console.Write("0x"+IntToString(U3[i*4+j])+", "); Console.WriteLine();}
			Console.WriteLine();
			Console.WriteLine("U4[]:"); for(i=0;i<64;i++){for(j=0;j<4;j++) Console.Write("0x"+IntToString(U4[i*4+j])+", "); Console.WriteLine();}

			Console.WriteLine();
			Console.WriteLine("rcon[]:"); for(i=0;i<5;i++){for(j=0;j<6;j++) Console.Write("0x"+ByteToString(rcon[i*6+j])+", "); Console.WriteLine();}

			Console.WriteLine();
			Console.WriteLine("Total initialization time: "+time+" ms.");
			Console.WriteLine();
		}
	}

    private static void GenerateLogAndAlogTables(int ROOT) {
        alog[0] = 1;
        for (int i = 1; i < 256; i++) {
            int j = (alog[i-1] << 1) ^ alog[i-1];
            if ((j & 0x100) != 0) j ^= ROOT;
            alog[i] = j;
        }
        for (int i = 1; i < 255; i++) log[alog[i]] = i;
    }

    private static void GenerateSBoxes() {
        byte[][] A = new byte[][] {
                new byte[] {1, 1, 1, 1, 1, 0, 0, 0},
                new byte[] {0, 1, 1, 1, 1, 1, 0, 0},
                new byte[] {0, 0, 1, 1, 1, 1, 1, 0},
                new byte[] {0, 0, 0, 1, 1, 1, 1, 1},
                new byte[] {1, 0, 0, 0, 1, 1, 1, 1},
                new byte[] {1, 1, 0, 0, 0, 1, 1, 1},
                new byte[] {1, 1, 1, 0, 0, 0, 1, 1},
                new byte[] {1, 1, 1, 1, 0, 0, 0, 1}
        };
        byte[] B = new byte[] { 0, 1, 1, 0, 0, 0, 1, 1};

        
        
        
        byte[][] box = Jagged.New<byte>(256, 8);
        box[1][7] = 1;
        for (int i = 2; i < 256; i++) {
            int j = alog[255 - log[i]];
            for (int t = 0; t < 8; t++)
                box[i][t] = (byte)((j >>> (7 - t)) & 0x01);
        }
        
        
        
        byte[][] cox = Jagged.New<byte>(256, 8);
        for (int i = 0; i < 256; i++)
            for (int t = 0; t < 8; t++) {
                cox[i][t] = B[t];
                for (int j = 0; j < 8; j++)
                    cox[i][t] = (byte)(cox[i][t] ^ (A[t][j] * box[i][j]));
            }
        
        
        
        for (int i = 0; i < 256; i++) {
            S[i] = (byte)(cox[i][0] << 7);
            for (int t = 1; t < 8; t++)
                S[i] = (byte)(S[i] ^ (cox[i][t] << (7-t)));
            Si[S[i] & 0xFF] = (byte) i;
        }
    }

    private static byte[][] GenerateInvertedGMatrix(byte[][] gMatrix) {
        byte[][] AA = Jagged.New<byte>(4, 8);
        for (int i = 0; i < 4; i++) {
            for (int j = 0; j < 4; j++) AA[i][j] = gMatrix[i][j];
            AA[i][i+4] = 1;
        }
        byte pivot, tmp;
        byte[][] iG = Jagged.New<byte>(4, 4);
        for (int i = 0; i < 4; i++) {
            pivot = AA[i][i];
            if (pivot == 0) {
                int t = i + 1;
                while ((AA[t][i] == 0) && (t < 4))
                    t++;
                if (t == 4)
                    throw new InvalidOperationException("G matrix is not invertible");
                else {
                    for (int j = 0; j < 8; j++) {
                        tmp = AA[i][j];
                        AA[i][j] = AA[t][j];
                        AA[t][j] = tmp;
                    }
                    pivot = AA[i][i];
                }
            }
            for (int j = 0; j < 8; j++)
                if (AA[i][j] != 0)
                    AA[i][j] = (byte)
                            alog[(255 + log[AA[i][j] & 0xFF] - log[pivot & 0xFF]) % 255];
            for (int t = 0; t < 4; t++)
                if (i != t) {
                    for (int j = i+1; j < 8; j++)
                        AA[t][j] = (byte)(AA[t][j] ^ (Mul(AA[i][j], AA[t][i])));
                    AA[t][i] = 0;
                }
        }
        for (int i = 0; i < 4; i++)
            for (int j = 0; j < 4; j++) iG[i][j] = AA[i][j + 4];

        return iG;
    }

    private static void GenerateTBoxes(byte[][] g, byte[][] iG) {
        for (int t = 0; t < 256; t++) {
            int s = S[t];
            T1[t] = Mul4(s, g[0]);
            T2[t] = Mul4(s, g[1]);
            T3[t] = Mul4(s, g[2]);
            T4[t] = Mul4(s, g[3]);

            s = Si[t];
            T5[t] = Mul4(s, iG[0]);
            T6[t] = Mul4(s, iG[1]);
            T7[t] = Mul4(s, iG[2]);
            T8[t] = Mul4(s, iG[3]);

            U1[t] = Mul4(t, iG[0]);
            U2[t] = Mul4(t, iG[1]);
            U3[t] = Mul4(t, iG[2]);
            U4[t] = Mul4(t, iG[3]);
        }
    }

	
	private static int Mul(int a, int b) {
		return ((a != 0) && (b != 0)) ?
				alog[(log[a & 0xFF] + log[b & 0xFF]) % 255] :
					0;
	}

	
	private static int Mul4(int a, byte[] b) {
		if (a == 0) return 0;
		a = log[a & 0xFF];
		int a0 = (b[0] != 0) ? alog[(a + log[b[0] & 0xFF]) % 255] & 0xFF : 0;
		int a1 = (b[1] != 0) ? alog[(a + log[b[1] & 0xFF]) % 255] & 0xFF : 0;
		int a2 = (b[2] != 0) ? alog[(a + log[b[2] & 0xFF]) % 255] & 0xFF : 0;
		int a3 = (b[3] != 0) ? alog[(a + log[b[3] & 0xFF]) % 255] & 0xFF : 0;
		return a0 << 24 | a1 << 16 | a2 << 8 | a3;
	}





	
	private static void
	BlockEncrypt(byte[] @in, byte[] result, int inOffset, object sessionKey) {
		if (RDEBUG) Trace(IN, "BlockEncrypt("+@in+", "+inOffset+", "+sessionKey+ ')');
		int[][] Ke = (int[][]) ((object[]) sessionKey)[0]; 
		int ROUNDS = Ke.Length - 1;
		int[] Ker = Ke[0];

		
		int t0   = ((@in[inOffset++] & 0xFF) << 24 |
				(@in[inOffset++] & 0xFF) << 16 |
				(@in[inOffset++] & 0xFF) <<  8 |
				(@in[inOffset++] & 0xFF)        ) ^ Ker[0];
		int t1   = ((@in[inOffset++] & 0xFF) << 24 |
				(@in[inOffset++] & 0xFF) << 16 |
				(@in[inOffset++] & 0xFF) <<  8 |
				(@in[inOffset++] & 0xFF)        ) ^ Ker[1];
		int t2   = ((@in[inOffset++] & 0xFF) << 24 |
				(@in[inOffset++] & 0xFF) << 16 |
				(@in[inOffset++] & 0xFF) <<  8 |
				(@in[inOffset++] & 0xFF)        ) ^ Ker[2];
		int t3   = ((@in[inOffset++] & 0xFF) << 24 |
				(@in[inOffset++] & 0xFF) << 16 |
				(@in[inOffset++] & 0xFF) <<  8 |
				(@in[inOffset++] & 0xFF)        ) ^ Ker[3];

		int a0, a1, a2, a3;
		for (int r = 1; r < ROUNDS; r++) {          
			Ker = Ke[r];
		a0   = (T1[(t0 >>> 24) & 0xFF] ^
				T2[(t1 >>> 16) & 0xFF] ^
				T3[(t2 >>>  8) & 0xFF] ^
				T4[ t3         & 0xFF]  ) ^ Ker[0];
		a1   = (T1[(t1 >>> 24) & 0xFF] ^
				T2[(t2 >>> 16) & 0xFF] ^
				T3[(t3 >>>  8) & 0xFF] ^
				T4[ t0         & 0xFF]  ) ^ Ker[1];
		a2   = (T1[(t2 >>> 24) & 0xFF] ^
				T2[(t3 >>> 16) & 0xFF] ^
				T3[(t0 >>>  8) & 0xFF] ^
				T4[ t1         & 0xFF]  ) ^ Ker[2];
		a3   = (T1[(t3 >>> 24) & 0xFF] ^
				T2[(t0 >>> 16) & 0xFF] ^
				T3[(t1 >>>  8) & 0xFF] ^
				T4[ t2         & 0xFF]  ) ^ Ker[3];
		t0 = a0;
		t1 = a1;
		t2 = a2;
		t3 = a3;
		if (RDEBUG && (logMINOR)) Console.WriteLine("CT"+r+ '=' +IntToString(t0)+IntToString(t1)+IntToString(t2)+IntToString(t3));
		}

		
		Ker = Ke[ROUNDS];
		int tt = Ker[0];
		result[ 0] = (byte)(S[(t0 >>> 24) & 0xFF] ^ (tt >>> 24));
		result[ 1] = (byte)(S[(t1 >>> 16) & 0xFF] ^ (tt >>> 16));
		result[ 2] = (byte)(S[(t2 >>>  8) & 0xFF] ^ (tt >>>  8));
		result[ 3] = (byte)(S[ t3         & 0xFF] ^  tt        );
		tt = Ker[1];
		result[ 4] = (byte)(S[(t1 >>> 24) & 0xFF] ^ (tt >>> 24));
		result[ 5] = (byte)(S[(t2 >>> 16) & 0xFF] ^ (tt >>> 16));
		result[ 6] = (byte)(S[(t3 >>>  8) & 0xFF] ^ (tt >>>  8));
		result[ 7] = (byte)(S[ t0         & 0xFF] ^  tt        );
		tt = Ker[2];
		result[ 8] = (byte)(S[(t2 >>> 24) & 0xFF] ^ (tt >>> 24));
		result[ 9] = (byte)(S[(t3 >>> 16) & 0xFF] ^ (tt >>> 16));
		result[10] = (byte)(S[(t0 >>>  8) & 0xFF] ^ (tt >>>  8));
		result[11] = (byte)(S[ t1         & 0xFF] ^  tt        );
		tt = Ker[3];
		result[12] = (byte)(S[(t3 >>> 24) & 0xFF] ^ (tt >>> 24));
		result[13] = (byte)(S[(t0 >>> 16) & 0xFF] ^ (tt >>> 16));
		result[14] = (byte)(S[(t1 >>>  8) & 0xFF] ^ (tt >>>  8));
		result[15] = (byte)(S[ t2         & 0xFF] ^  tt        );
		if (RDEBUG && (logMINOR)) {
			Console.WriteLine("CT="+ToString(result));
			Console.WriteLine();
		}
		if (RDEBUG) Trace(OUT, "BlockEncrypt()");
	}

	
	private static void
	BlockEncrypt256(byte[] @in, byte[] result, int inOffset, object sessionKey) {
		if (RDEBUG) Trace(IN, "BlockEncrypt256("+@in+", "+inOffset+", "+sessionKey+ ')');
		int[][] Ke = (int[][]) ((object[]) sessionKey)[0]; 
		int ROUNDS = Ke.Length - 1;
		int[] Ker = Ke[0];

		
		int t0   = ((@in[inOffset++] & 0xFF) << 24 |
				(@in[inOffset++] & 0xFF) << 16 |
				(@in[inOffset++] & 0xFF) <<  8 |
				(@in[inOffset++] & 0xFF)        ) ^ Ker[0];
		int t1   = ((@in[inOffset++] & 0xFF) << 24 |
				(@in[inOffset++] & 0xFF) << 16 |
				(@in[inOffset++] & 0xFF) <<  8 |
				(@in[inOffset++] & 0xFF)        ) ^ Ker[1];
		int t2   = ((@in[inOffset++] & 0xFF) << 24 |
				(@in[inOffset++] & 0xFF) << 16 |
				(@in[inOffset++] & 0xFF) <<  8 |
				(@in[inOffset++] & 0xFF)        ) ^ Ker[2];
		int t3   = ((@in[inOffset++] & 0xFF) << 24 |
				(@in[inOffset++] & 0xFF) << 16 |
				(@in[inOffset++] & 0xFF) <<  8 |
				(@in[inOffset++] & 0xFF)        ) ^ Ker[3];
		int t4   = ((@in[inOffset++] & 0xFF) << 24 |
				(@in[inOffset++] & 0xFF) << 16 |
				(@in[inOffset++] & 0xFF) <<  8 |
				(@in[inOffset++] & 0xFF)        ) ^ Ker[4];
		int t5   = ((@in[inOffset++] & 0xFF) << 24 |
				(@in[inOffset++] & 0xFF) << 16 |
				(@in[inOffset++] & 0xFF) <<  8 |
				(@in[inOffset++] & 0xFF)        ) ^ Ker[5];
		int t6   = ((@in[inOffset++] & 0xFF) << 24 |
				(@in[inOffset++] & 0xFF) << 16 |
				(@in[inOffset++] & 0xFF) <<  8 |
				(@in[inOffset++] & 0xFF)        ) ^ Ker[6];
		int t7   = ((@in[inOffset++] & 0xFF) << 24 |
				(@in[inOffset++] & 0xFF) << 16 |
				(@in[inOffset++] & 0xFF) <<  8 |
				(@in[inOffset++] & 0xFF)        ) ^ Ker[7];

		int a0, a1, a2, a3, a4, a5, a6, a7;
		for (int r = 1; r < ROUNDS; r++) {          
			Ker = Ke[r];
		a0   = (T1[(t0 >>> 24) & 0xFF] ^
				T2[(t1 >>> 16) & 0xFF] ^
				T3[(t3 >>>  8) & 0xFF] ^
				T4[ t4         & 0xFF]  ) ^ Ker[0];

		a1   = (T1[(t1 >>> 24) & 0xFF] ^
				T2[(t2 >>> 16) & 0xFF] ^
				T3[(t4 >>>  8) & 0xFF] ^
				T4[ t5         & 0xFF]  ) ^ Ker[1];

		a2   = (T1[(t2 >>> 24) & 0xFF] ^
				T2[(t3 >>> 16) & 0xFF] ^
				T3[(t5 >>>  8) & 0xFF] ^
				T4[ t6         & 0xFF]  ) ^ Ker[2];

		a3   = (T1[(t3 >>> 24) & 0xFF] ^
				T2[(t4 >>> 16) & 0xFF] ^
				T3[(t6 >>>  8) & 0xFF] ^
				T4[ t7         & 0xFF]  ) ^ Ker[3];

		a4   = (T1[(t4 >>> 24) & 0xFF] ^
				T2[(t5 >>> 16) & 0xFF] ^
				T3[(t7 >>>  8) & 0xFF] ^
				T4[ t0         & 0xFF]  ) ^ Ker[4];

		a5   = (T1[(t5 >>> 24) & 0xFF] ^
				T2[(t6 >>> 16) & 0xFF] ^
				T3[(t0 >>>  8) & 0xFF] ^
				T4[ t1         & 0xFF]  ) ^ Ker[5];

		a6   = (T1[(t6 >>> 24) & 0xFF] ^
				T2[(t7 >>> 16) & 0xFF] ^
				T3[(t1 >>>  8) & 0xFF] ^
				T4[ t2         & 0xFF]  ) ^ Ker[6];

		a7   = (T1[(t7 >>> 24) & 0xFF] ^
				T2[(t0 >>> 16) & 0xFF] ^
				T3[(t2 >>>  8) & 0xFF] ^
				T4[ t3         & 0xFF]  ) ^ Ker[7];
		t0 = a0;
		t1 = a1;
		t2 = a2;
		t3 = a3;
		t4 = a4;
		t5 = a5;
		t6 = a6;
		t7 = a7;
		if (RDEBUG && (logMINOR)) Console.WriteLine("CT"+r+ '=' +IntToString(t0)+IntToString(t1)+IntToString(t2)+IntToString(t3));
		}

		
		Ker = Ke[ROUNDS];
		int tt = Ker[0];
		result[ 0] = (byte)(S[(t0 >>> 24) & 0xFF] ^ (tt >>> 24));
		result[ 1] = (byte)(S[(t1 >>> 16) & 0xFF] ^ (tt >>> 16));
		result[ 2] = (byte)(S[(t3 >>>  8) & 0xFF] ^ (tt >>>  8));
		result[ 3] = (byte)(S[ t4         & 0xFF] ^  tt        );
		tt = Ker[1];             
		result[ 4] = (byte)(S[(t1 >>> 24) & 0xFF] ^ (tt >>> 24));
		result[ 5] = (byte)(S[(t2 >>> 16) & 0xFF] ^ (tt >>> 16));
		result[ 6] = (byte)(S[(t4 >>>  8) & 0xFF] ^ (tt >>>  8));
		result[ 7] = (byte)(S[ t5         & 0xFF] ^  tt        );
		tt = Ker[2];             
		result[ 8] = (byte)(S[(t2 >>> 24) & 0xFF] ^ (tt >>> 24));
		result[ 9] = (byte)(S[(t3 >>> 16) & 0xFF] ^ (tt >>> 16));
		result[10] = (byte)(S[(t5 >>>  8) & 0xFF] ^ (tt >>>  8));
		result[11] = (byte)(S[ t6         & 0xFF] ^  tt        );
		tt = Ker[3];             
		result[12] = (byte)(S[(t3 >>> 24) & 0xFF] ^ (tt >>> 24));
		result[13] = (byte)(S[(t4 >>> 16) & 0xFF] ^ (tt >>> 16));
		result[14] = (byte)(S[(t6 >>>  8) & 0xFF] ^ (tt >>>  8));
		result[15] = (byte)(S[ t7         & 0xFF] ^  tt        );
		tt = Ker[4];             
		result[16] = (byte)(S[(t4 >>> 24) & 0xFF] ^ (tt >>> 24));
		result[17] = (byte)(S[(t5 >>> 16) & 0xFF] ^ (tt >>> 16));
		result[18] = (byte)(S[(t7 >>>  8) & 0xFF] ^ (tt >>>  8));
		result[19] = (byte)(S[ t0         & 0xFF] ^  tt        );
		tt = Ker[5];             
		result[20] = (byte)(S[(t5 >>> 24) & 0xFF] ^ (tt >>> 24));
		result[21] = (byte)(S[(t6 >>> 16) & 0xFF] ^ (tt >>> 16));
		result[22] = (byte)(S[(t0 >>>  8) & 0xFF] ^ (tt >>>  8));
		result[23] = (byte)(S[ t1         & 0xFF] ^  tt        );
		tt = Ker[6];             
		result[24] = (byte)(S[(t6 >>> 24) & 0xFF] ^ (tt >>> 24));
		result[25] = (byte)(S[(t7 >>> 16) & 0xFF] ^ (tt >>> 16));
		result[26] = (byte)(S[(t1 >>>  8) & 0xFF] ^ (tt >>>  8));
		result[27] = (byte)(S[ t2         & 0xFF] ^  tt        );
		tt = Ker[7];             
		result[28] = (byte)(S[(t7 >>> 24) & 0xFF] ^ (tt >>> 24));
		result[29] = (byte)(S[(t0 >>> 16) & 0xFF] ^ (tt >>> 16));
		result[30] = (byte)(S[(t2 >>>  8) & 0xFF] ^ (tt >>>  8));
		result[31] = (byte)(S[ t3         & 0xFF] ^  tt        );
		if (RDEBUG && (logMINOR)) {
			Console.WriteLine("CT="+ToString(result));
			Console.WriteLine();
		}
		if (RDEBUG) Trace(OUT, "BlockEncrypt()");
	}
	
	private static void
	BlockDecrypt(byte[] @in, byte[] result, int inOffset, object sessionKey) {
		if (RDEBUG) Trace(IN, "BlockDecrypt("+@in+", "+inOffset+", "+sessionKey+ ')');
		int[][] Kd = (int[][]) ((object[]) sessionKey)[1]; 
		int ROUNDS = Kd.Length - 1;
		int[] Kdr = Kd[0];

		
		int t0   = ((@in[inOffset++] & 0xFF) << 24 |
				(@in[inOffset++] & 0xFF) << 16 |
				(@in[inOffset++] & 0xFF) <<  8 |
				(@in[inOffset++] & 0xFF)        ) ^ Kdr[0];
		int t1   = ((@in[inOffset++] & 0xFF) << 24 |
				(@in[inOffset++] & 0xFF) << 16 |
				(@in[inOffset++] & 0xFF) <<  8 |
				(@in[inOffset++] & 0xFF)        ) ^ Kdr[1];
		int t2   = ((@in[inOffset++] & 0xFF) << 24 |
				(@in[inOffset++] & 0xFF) << 16 |
				(@in[inOffset++] & 0xFF) <<  8 |
				(@in[inOffset++] & 0xFF)        ) ^ Kdr[2];
		int t3   = ((@in[inOffset++] & 0xFF) << 24 |
				(@in[inOffset++] & 0xFF) << 16 |
				(@in[inOffset++] & 0xFF) <<  8 |
				(@in[inOffset++] & 0xFF)        ) ^ Kdr[3];

		int a0, a1, a2, a3;
		for (int r = 1; r < ROUNDS; r++) {          
			Kdr = Kd[r];
		a0   = (T5[(t0 >>> 24) & 0xFF] ^
				T6[(t3 >>> 16) & 0xFF] ^
				T7[(t2 >>>  8) & 0xFF] ^
				T8[ t1         & 0xFF]  ) ^ Kdr[0];
		a1   = (T5[(t1 >>> 24) & 0xFF] ^
				T6[(t0 >>> 16) & 0xFF] ^
				T7[(t3 >>>  8) & 0xFF] ^
				T8[ t2         & 0xFF]  ) ^ Kdr[1];
		a2   = (T5[(t2 >>> 24) & 0xFF] ^
				T6[(t1 >>> 16) & 0xFF] ^
				T7[(t0 >>>  8) & 0xFF] ^
				T8[ t3         & 0xFF]  ) ^ Kdr[2];
		a3   = (T5[(t3 >>> 24) & 0xFF] ^
				T6[(t2 >>> 16) & 0xFF] ^
				T7[(t1 >>>  8) & 0xFF] ^
				T8[ t0         & 0xFF]  ) ^ Kdr[3];
		t0 = a0;
		t1 = a1;
		t2 = a2;
		t3 = a3;
		if (RDEBUG && (logMINOR)) Console.WriteLine("PT"+r+ '=' +IntToString(t0)+IntToString(t1)+IntToString(t2)+IntToString(t3));
		}

		
		Kdr = Kd[ROUNDS];
		int tt = Kdr[0];
		result[ 0] = (byte)(Si[(t0 >>> 24) & 0xFF] ^ (tt >>> 24));
		result[ 1] = (byte)(Si[(t3 >>> 16) & 0xFF] ^ (tt >>> 16));
		result[ 2] = (byte)(Si[(t2 >>>  8) & 0xFF] ^ (tt >>>  8));
		result[ 3] = (byte)(Si[ t1         & 0xFF] ^  tt        );
		tt = Kdr[1];
		result[ 4] = (byte)(Si[(t1 >>> 24) & 0xFF] ^ (tt >>> 24));
		result[ 5] = (byte)(Si[(t0 >>> 16) & 0xFF] ^ (tt >>> 16));
		result[ 6] = (byte)(Si[(t3 >>>  8) & 0xFF] ^ (tt >>>  8));
		result[ 7] = (byte)(Si[ t2         & 0xFF] ^  tt        );
		tt = Kdr[2];
		result[ 8] = (byte)(Si[(t2 >>> 24) & 0xFF] ^ (tt >>> 24));
		result[ 9] = (byte)(Si[(t1 >>> 16) & 0xFF] ^ (tt >>> 16));
		result[10] = (byte)(Si[(t0 >>>  8) & 0xFF] ^ (tt >>>  8));
		result[11] = (byte)(Si[ t3         & 0xFF] ^  tt        );
		tt = Kdr[3];
		result[12] = (byte)(Si[(t3 >>> 24) & 0xFF] ^ (tt >>> 24));
		result[13] = (byte)(Si[(t2 >>> 16) & 0xFF] ^ (tt >>> 16));
		result[14] = (byte)(Si[(t1 >>>  8) & 0xFF] ^ (tt >>>  8));
		result[15] = (byte)(Si[ t0         & 0xFF] ^  tt        );
		if (RDEBUG && (logMINOR)) {
			Console.WriteLine("PT="+ToString(result));
			Console.WriteLine();
		}
		if (RDEBUG) Trace(OUT, "BlockDecrypt()");
	}
	
	private static void
	BlockDecrypt256(byte[] @in, byte[] result, int inOffset, object sessionKey) {
		if (RDEBUG) Trace(IN, "BlockDecrypt("+@in+", "+inOffset+", "+sessionKey+ ')');
		int[][] Kd = (int[][]) ((object[]) sessionKey)[1]; 
		int ROUNDS = Kd.Length - 1;
		int[] Kdr = Kd[0];

		
		int t0   = ((@in[inOffset++] & 0xFF) << 24 |
				(@in[inOffset++] & 0xFF) << 16 |
				(@in[inOffset++] & 0xFF) <<  8 |
				(@in[inOffset++] & 0xFF)        ) ^ Kdr[0];
		int t1   = ((@in[inOffset++] & 0xFF) << 24 |
				(@in[inOffset++] & 0xFF) << 16 |
				(@in[inOffset++] & 0xFF) <<  8 |
				(@in[inOffset++] & 0xFF)        ) ^ Kdr[1];
		int t2   = ((@in[inOffset++] & 0xFF) << 24 |
				(@in[inOffset++] & 0xFF) << 16 |
				(@in[inOffset++] & 0xFF) <<  8 |
				(@in[inOffset++] & 0xFF)        ) ^ Kdr[2];
		int t3   = ((@in[inOffset++] & 0xFF) << 24 |
				(@in[inOffset++] & 0xFF) << 16 |
				(@in[inOffset++] & 0xFF) <<  8 |
				(@in[inOffset++] & 0xFF)        ) ^ Kdr[3];
		int t4   = ((@in[inOffset++] & 0xFF) << 24 |
				(@in[inOffset++] & 0xFF) << 16 |
				(@in[inOffset++] & 0xFF) <<  8 |
				(@in[inOffset++] & 0xFF)        ) ^ Kdr[4];
		int t5   = ((@in[inOffset++] & 0xFF) << 24 |
				(@in[inOffset++] & 0xFF) << 16 |
				(@in[inOffset++] & 0xFF) <<  8 |
				(@in[inOffset++] & 0xFF)        ) ^ Kdr[5];
		int t6   = ((@in[inOffset++] & 0xFF) << 24 |
				(@in[inOffset++] & 0xFF) << 16 |
				(@in[inOffset++] & 0xFF) <<  8 |
				(@in[inOffset++] & 0xFF)        ) ^ Kdr[6];
		int t7   = ((@in[inOffset++] & 0xFF) << 24 |
				(@in[inOffset++] & 0xFF) << 16 |
				(@in[inOffset++] & 0xFF) <<  8 |
				(@in[inOffset++] & 0xFF)        ) ^ Kdr[7];

		int a0, a1, a2, a3, a4, a5, a6, a7;
		for (int r = 1; r < ROUNDS; r++) {          
			Kdr = Kd[r];
		a0   = (T5[(t0 >>> 24) & 0xFF] ^
				T6[(t7 >>> 16) & 0xFF] ^
				T7[(t5 >>>  8) & 0xFF] ^
				T8[ t4         & 0xFF]  ) ^ Kdr[0];

		a1   = (T5[(t1 >>> 24) & 0xFF] ^
				T6[(t0 >>> 16) & 0xFF] ^
				T7[(t6 >>>  8) & 0xFF] ^
				T8[ t5         & 0xFF]  ) ^ Kdr[1];

		a2   = (T5[(t2 >>> 24) & 0xFF] ^
				T6[(t1 >>> 16) & 0xFF] ^
				T7[(t7 >>>  8) & 0xFF] ^
				T8[ t6         & 0xFF]  ) ^ Kdr[2];

		a3   = (T5[(t3 >>> 24) & 0xFF] ^
				T6[(t2 >>> 16) & 0xFF] ^
				T7[(t0 >>>  8) & 0xFF] ^
				T8[ t7         & 0xFF]  ) ^ Kdr[3];

		a4   = (T5[(t4 >>> 24) & 0xFF] ^
				T6[(t3 >>> 16) & 0xFF] ^
				T7[(t1 >>>  8) & 0xFF] ^
				T8[ t0         & 0xFF]  ) ^ Kdr[4];

		a5   = (T5[(t5 >>> 24) & 0xFF] ^
				T6[(t4 >>> 16) & 0xFF] ^
				T7[(t2 >>>  8) & 0xFF] ^
				T8[ t1         & 0xFF]  ) ^ Kdr[5];

		a6   = (T5[(t6 >>> 24) & 0xFF] ^
				T6[(t5 >>> 16) & 0xFF] ^
				T7[(t3 >>>  8) & 0xFF] ^
				T8[ t2         & 0xFF]  ) ^ Kdr[6];

		a7   = (T5[(t7 >>> 24) & 0xFF] ^
				T6[(t6 >>> 16) & 0xFF] ^
				T7[(t4 >>>  8) & 0xFF] ^
				T8[ t3         & 0xFF]  ) ^ Kdr[7];
		t0 = a0;
		t1 = a1;
		t2 = a2;
		t3 = a3;
		t4 = a4;
		t5 = a5;
		t6 = a6;
		t7 = a7;
		if (RDEBUG && (logMINOR)) Console.WriteLine("PT"+r+ '=' +IntToString(t0)+IntToString(t1)+IntToString(t2)+IntToString(t3));
		}

		
		Kdr = Kd[ROUNDS];
		int tt = Kdr[0];
		result[ 0] = (byte)(Si[(t0 >>> 24) & 0xFF] ^ (tt >>> 24));
		result[ 1] = (byte)(Si[(t7 >>> 16) & 0xFF] ^ (tt >>> 16));
		result[ 2] = (byte)(Si[(t5 >>>  8) & 0xFF] ^ (tt >>>  8));
		result[ 3] = (byte)(Si[ t4         & 0xFF] ^  tt        );
		tt = Kdr[1];              
		result[ 4] = (byte)(Si[(t1 >>> 24) & 0xFF] ^ (tt >>> 24));
		result[ 5] = (byte)(Si[(t0 >>> 16) & 0xFF] ^ (tt >>> 16));
		result[ 6] = (byte)(Si[(t6 >>>  8) & 0xFF] ^ (tt >>>  8));
		result[ 7] = (byte)(Si[ t5         & 0xFF] ^  tt        );
		tt = Kdr[2];              
		result[ 8] = (byte)(Si[(t2 >>> 24) & 0xFF] ^ (tt >>> 24));
		result[ 9] = (byte)(Si[(t1 >>> 16) & 0xFF] ^ (tt >>> 16));
		result[10] = (byte)(Si[(t7 >>>  8) & 0xFF] ^ (tt >>>  8));
		result[11] = (byte)(Si[ t6         & 0xFF] ^  tt        );
		tt = Kdr[3];              
		result[12] = (byte)(Si[(t3 >>> 24) & 0xFF] ^ (tt >>> 24));
		result[13] = (byte)(Si[(t2 >>> 16) & 0xFF] ^ (tt >>> 16));
		result[14] = (byte)(Si[(t0 >>>  8) & 0xFF] ^ (tt >>>  8));
		result[15] = (byte)(Si[ t7         & 0xFF] ^  tt        );
		tt = Kdr[4];              
		result[16] = (byte)(Si[(t4 >>> 24) & 0xFF] ^ (tt >>> 24));
		result[17] = (byte)(Si[(t3 >>> 16) & 0xFF] ^ (tt >>> 16));
		result[18] = (byte)(Si[(t1 >>>  8) & 0xFF] ^ (tt >>>  8));
		result[19] = (byte)(Si[ t0         & 0xFF] ^  tt        );
		tt = Kdr[5];              
		result[20] = (byte)(Si[(t5 >>> 24) & 0xFF] ^ (tt >>> 24));
		result[21] = (byte)(Si[(t4 >>> 16) & 0xFF] ^ (tt >>> 16));
		result[22] = (byte)(Si[(t2 >>>  8) & 0xFF] ^ (tt >>>  8));
		result[23] = (byte)(Si[ t1         & 0xFF] ^  tt        );
		tt = Kdr[6];              
		result[24] = (byte)(Si[(t6 >>> 24) & 0xFF] ^ (tt >>> 24));
		result[25] = (byte)(Si[(t5 >>> 16) & 0xFF] ^ (tt >>> 16));
		result[26] = (byte)(Si[(t3 >>>  8) & 0xFF] ^ (tt >>>  8));
		result[27] = (byte)(Si[ t2         & 0xFF] ^  tt        );
		tt = Kdr[7];              
		result[28] = (byte)(Si[(t7 >>> 24) & 0xFF] ^ (tt >>> 24));
		result[29] = (byte)(Si[(t6 >>> 16) & 0xFF] ^ (tt >>> 16));
		result[30] = (byte)(Si[(t4 >>>  8) & 0xFF] ^ (tt >>>  8));
		result[31] = (byte)(Si[ t3         & 0xFF] ^  tt        );
		if (RDEBUG && (logMINOR)) {
			Console.WriteLine("PT="+ToString(result));
			Console.WriteLine();
		}
		if (RDEBUG) Trace(OUT, "BlockDecrypt()");
	}

	
	internal static bool Self_test() {
		return Self_test(BLOCK_SIZE);
	}





	
	internal static int BlockSize() {
		return BLOCK_SIZE;
	}

	
	internal static object MakeKey(byte[] k, int blockSize) {
		if (RDEBUG) Trace(IN, "MakeKey("+k+", "+blockSize+ ')');
		if (k == null)
			throw new InvalidKeyException("Empty key");
		if (!((k.Length == 16) || (k.Length == 24) || (k.Length == 32)))
			throw new InvalidKeyException("Incorrect key length");
		int ROUNDS = GetRounds(k.Length, blockSize);
		int BC = blockSize / 4;
		int BCshift;
		if (BC == 4)
			BCshift = 2;
		else if (BC == 8)
			BCshift = 3;
		else
			
			throw new InvalidKeyException("Unsupported block size: "+blockSize);
		int[][] Ke = Jagged.New<int>(ROUNDS + 1, BC); 
		int[][] Kd = Jagged.New<int>(ROUNDS + 1, BC); 
		int ROUND_KEY_COUNT = (ROUNDS + 1) << BCshift;
		int KC = k.Length / 4;
		int[] tk = new int[KC];
		int i, j;

		
		for (i = 0, j = 0; i < KC; )
			tk[i++] = (k[j++] & 0xFF) << 24 |
			(k[j++] & 0xFF) << 16 |
			(k[j++] & 0xFF) <<  8 |
			(k[j++] & 0xFF);
		
		int t = 0;
		for (j = 0; (j < KC) && (t < ROUND_KEY_COUNT); j++, t++) {
			Ke[t >>> BCshift][t & (BC-1)] = tk[j];
			Kd[ROUNDS - (t >>> BCshift)][t & (BC-1)] = tk[j];
		}
		int tt, rconpointer = 0;
		while (t < ROUND_KEY_COUNT) {
			
			tt = tk[KC - 1];
			tk[0] ^= (S[(tt >>> 16) & 0xFF] & 0xFF) << 24 ^
			(S[(tt >>>  8) & 0xFF] & 0xFF) << 16 ^
			(S[ tt         & 0xFF] & 0xFF) <<  8 ^
			(S[(tt >>> 24) & 0xFF] & 0xFF)       ^
			(rcon[rconpointer++]   & 0xFF) << 24;
			if (KC != 8)
				for (i = 1, j = 0; i < KC; ) {
					
					
					
					tk[i] ^= tk[j++];
					i++;
				}
			else {
				for (i = 1, j = 0; i < KC / 2; ) {
					
					
					
					tk[i] ^= tk[j++];
					i++;
				}
				tt = tk[KC / 2 - 1];
				tk[KC / 2] ^= (S[ tt         & 0xFF] & 0xFF)       ^
				(S[(tt >>>  8) & 0xFF] & 0xFF) <<  8 ^
				(S[(tt >>> 16) & 0xFF] & 0xFF) << 16 ^
				(S[(tt >>> 24) & 0xFF] & 0xFF) << 24;
				for (j = KC / 2, i = j + 1; i < KC; ) {
					
					
					
					tk[i] ^= tk[j++];
					i++;
				}
			}
			
			for (j = 0; (j < KC) && (t < ROUND_KEY_COUNT); j++, t++) {
				Ke[t >>> BCshift][t & (BC-1)] = tk[j];
				Kd[ROUNDS - (t >>> BCshift)][t & (BC-1)] = tk[j];
			}
		}
		for (int r = 1; r < ROUNDS; r++)    
			for (j = 0; j < BC; j++) {
				tt = Kd[r][j];
				Kd[r][j] = U1[(tt >>> 24) & 0xFF] ^
				U2[(tt >>> 16) & 0xFF] ^
				U3[(tt >>>  8) & 0xFF] ^
				U4[ tt         & 0xFF];
			}
		
		
		Object[] sessionKey = new object[] {Ke, Kd};
		if (RDEBUG) Trace(OUT, "MakeKey()");
		return sessionKey;
	}

	
	internal static void
	BlockEncrypt(byte[] @in, byte[] result, int inOffset, object sessionKey, int blockSize) {
		if (blockSize == BLOCK_SIZE) {
			BlockEncrypt(@in, result, inOffset, sessionKey);
			return;
		}
		if (blockSize == 256/8) {
			BlockEncrypt256(@in, result, inOffset, sessionKey);
			return;
		}
		if (RDEBUG) Trace(IN, "BlockEncrypt("+@in+", "+inOffset+", "+sessionKey+", "+blockSize+ ')');
		Object[] sKey = (object[]) sessionKey; 
		int[][] Ke = (int[][]) sKey[0];

		int BC = blockSize / 4;
		int ROUNDS = Ke.Length - 1;
		int SC = BC == 4 ? 0 : (BC == 6 ? 1 : 2);
		int s1 = shifts[SC][1][0];
		int s2 = shifts[SC][2][0];
		int s3 = shifts[SC][3][0];
		int[] a = new int[BC];
		int[] t = new int[BC]; 
		int i;
		int j = 0, tt;

		for (i = 0; i < BC; i++)                   
		t[i] = ((@in[inOffset++] & 0xFF) << 24 |
				(@in[inOffset++] & 0xFF) << 16 |
				(@in[inOffset++] & 0xFF) <<  8 |
				(@in[inOffset++] & 0xFF)        ) ^ Ke[0][i];
		for (int r = 1; r < ROUNDS; r++) {          
			for (i = 0; i < BC; i++)
				a[i] = (T1[(t[ i           ] >>> 24) & 0xFF] ^
						T2[(t[(i + s1) % BC] >>> 16) & 0xFF] ^
						T3[(t[(i + s2) % BC] >>>  8) & 0xFF] ^
						T4[ t[(i + s3) % BC]         & 0xFF]  ) ^ Ke[r][i];
			Array.Copy(a, 0, t, 0, BC);
			if (RDEBUG && (logMINOR)) Console.WriteLine("CT"+r+ '=' +ToString(t));
		}
		for (i = 0; i < BC; i++) {                   
			tt = Ke[ROUNDS][i];
			result[j++] = (byte)(S[(t[ i           ] >>> 24) & 0xFF] ^ (tt >>> 24));
			result[j++] = (byte)(S[(t[(i + s1) % BC] >>> 16) & 0xFF] ^ (tt >>> 16));
			result[j++] = (byte)(S[(t[(i + s2) % BC] >>>  8) & 0xFF] ^ (tt >>>  8));
			result[j++] = (byte)(S[ t[(i + s3) % BC]         & 0xFF] ^ tt);
		}
		if (RDEBUG && (logMINOR)) {
			Console.WriteLine("CT="+ToString(result));
			Console.WriteLine();
		}
		if (RDEBUG) Trace(OUT, "BlockEncrypt()");
	}

	
	internal static void
	BlockDecrypt(byte[] @in, byte[] result, int inOffset, object sessionKey, int blockSize) {
		if (blockSize == BLOCK_SIZE) {
			BlockDecrypt(@in, result, inOffset, sessionKey);
			return;
		}
		if (blockSize == 256/8) {
			BlockDecrypt256(@in, result, inOffset, sessionKey);
			return;
		}

		if (RDEBUG) Trace(IN, "BlockDecrypt("+@in+", "+inOffset+", "+sessionKey+", "+blockSize+ ')');
		Object[] sKey = (object[]) sessionKey; 
		int[][] Kd = (int[][]) sKey[1];

		int BC = blockSize / 4;
		int ROUNDS = Kd.Length - 1;
		int SC = BC == 4 ? 0 : (BC == 6 ? 1 : 2);
		int s1 = shifts[SC][1][1];
		int s2 = shifts[SC][2][1];
		int s3 = shifts[SC][3][1];
		int[] a = new int[BC];
		int[] t = new int[BC]; 
		int i;
		int j = 0, tt;

		for (i = 0; i < BC; i++)                   
			t[i] = ((@in[inOffset++] & 0xFF) << 24 |
					(@in[inOffset++] & 0xFF) << 16 |
					(@in[inOffset++] & 0xFF) <<  8 |
					(@in[inOffset++] & 0xFF)        ) ^ Kd[0][i];
		for (int r = 1; r < ROUNDS; r++) {          
			for (i = 0; i < BC; i++)
				a[i] = (T5[(t[ i           ] >>> 24) & 0xFF] ^
						T6[(t[(i + s1) % BC] >>> 16) & 0xFF] ^
						T7[(t[(i + s2) % BC] >>>  8) & 0xFF] ^
						T8[ t[(i + s3) % BC]         & 0xFF]  ) ^ Kd[r][i];
			Array.Copy(a, 0, t, 0, BC);
			if (RDEBUG && (logMINOR)) Console.WriteLine("PT"+r+ '=' +ToString(t));
		}
		for (i = 0; i < BC; i++) {                   
			tt = Kd[ROUNDS][i];
			result[j++] = (byte)(Si[(t[ i           ] >>> 24) & 0xFF] ^ (tt >>> 24));
			result[j++] = (byte)(Si[(t[(i + s1) % BC] >>> 16) & 0xFF] ^ (tt >>> 16));
			result[j++] = (byte)(Si[(t[(i + s2) % BC] >>>  8) & 0xFF] ^ (tt >>>  8));
			result[j++] = (byte)(Si[ t[(i + s3) % BC]         & 0xFF] ^ tt);
		}
		if (RDEBUG && (logMINOR)) {
			Console.WriteLine("PT="+ToString(result));
			Console.WriteLine();
		}
		if (RDEBUG) Trace(OUT, "BlockDecrypt()");
	}

	
	private static bool Self_test(int keysize) {
		if (RDEBUG) Trace(IN, "Self_test("+keysize+ ')');
		bool ok = false;
		try {
			byte[] kb = new byte[keysize];
			byte[] pt = new byte[BLOCK_SIZE];
			int i;

			for (i = 0; i < keysize; i++)
				kb[i] = (byte) i;
			for (i = 0; i < BLOCK_SIZE; i++)
				pt[i] = (byte) i;

			if (RDEBUG && (logMINOR)) {
				Console.WriteLine("==========");
				Console.WriteLine();
				Console.WriteLine("KEYSIZE="+(8*keysize));
				Console.WriteLine("KEY="+ToString(kb));
				Console.WriteLine();
			}
			Object key = MakeKey(kb, BLOCK_SIZE);

			if (RDEBUG && (logMINOR)) {
				Console.WriteLine("Intermediate Ciphertext Values (Encryption)");
				Console.WriteLine();
				Console.WriteLine("PT="+ToString(pt));
			}
			byte[] ct = new byte[BLOCK_SIZE];
			BlockEncrypt(pt, ct, 0, key, BLOCK_SIZE);

			if (RDEBUG && (logMINOR)) {
				Console.WriteLine("Intermediate Plaintext Values (Decryption)");
				Console.WriteLine();
				Console.WriteLine("CT="+ToString(ct));
			}
			byte[] cpt = new byte[BLOCK_SIZE];
			BlockDecrypt(ct, cpt, 0, key, BLOCK_SIZE);

			ok = AreEqual(pt, cpt);
			if (!ok)
				throw new InvalidOperationException("Symmetric operation failed");
		}
		catch (Exception x) {
			if (RDEBUG && (debuglevel > 0)) {
				Debug("Exception encountered during self-test: " + x.Message);
				Console.Error.WriteLine(x);
			}
		}
		if (RDEBUG && (debuglevel > 0)) Debug("Self-test OK? " + ok);
		if (RDEBUG) Trace(OUT, "Self_test()");
		return ok;
	}

	
	private static int GetRounds(int keySize, int blockSize) {
		switch (keySize) {
		case 16:
			return blockSize == 16 ? 10 : (blockSize == 24 ? 12 : 14);
		case 24:
			return blockSize != 32 ? 12 : 14;
		default: 
			return 14;
		}
	}





	
	private static bool AreEqual(byte[] a, byte[] b) {
		int aLength = a.Length;
		if (aLength != b.Length)
			return false;
		for (int i = 0; i < aLength; i++)
			if (a[i] != b[i])
				return false;
		return true;
	}

	
	private static string ByteToString(int n) {
		char[] buf = {
				HEX_DIGITS[(n >>> 4) & 0x0F],
				HEX_DIGITS[ n        & 0x0F]
		};
		return new string(buf);
	}

	
	private static string IntToString(int n) {
		char[] buf = new char[8];
		for (int i = 7; i >= 0; i--) {
			buf[i] = HEX_DIGITS[n & 0x0F];
			n >>>= 4;
		}
		return new string(buf);
	}

	
	private static string ToString(byte[] ba) {
		int length = ba.Length;
		char[] buf = new char[length * 2];
		for (int i = 0, j = 0, k; i < length; ) {
			k = ba[i++];
			buf[j++] = HEX_DIGITS[(k >>> 4) & 0x0F];
			buf[j++] = HEX_DIGITS[ k        & 0x0F];
		}
		return new string(buf);
	}

	
	private static string ToString(int[] ia) {
		int length = ia.Length;
		char[] buf = new char[length * 8];
		for (int i = 0, j = 0, k; i < length; i++) {
			k = ia[i];
			buf[j++] = HEX_DIGITS[(k >>> 28) & 0x0F];
			buf[j++] = HEX_DIGITS[(k >>> 24) & 0x0F];
			buf[j++] = HEX_DIGITS[(k >>> 20) & 0x0F];
			buf[j++] = HEX_DIGITS[(k >>> 16) & 0x0F];
			buf[j++] = HEX_DIGITS[(k >>> 12) & 0x0F];
			buf[j++] = HEX_DIGITS[(k >>>  8) & 0x0F];
			buf[j++] = HEX_DIGITS[(k >>>  4) & 0x0F];
			buf[j++] = HEX_DIGITS[ k         & 0x0F];
		}
		return new string(buf);
	}





	}
