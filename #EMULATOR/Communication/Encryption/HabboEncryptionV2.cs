using System;
using System.Text;

using Plus.Utilities;
using Plus.Communication.Encryption.Keys;
using Plus.Communication.Encryption.Crypto.RSA;
using Plus.Communication.Encryption.KeyExchange;

namespace Plus.Communication.Encryption
{
    public static class HabboEncryptionV2
    {
        private static RSAKey Rsa;
        private static DiffieHellman DiffieHellman;

        public static void Initialize(RSAKeys keys)
        {
            Rsa = RSAKey.ParsePrivateKey(keys.N, keys.E, keys.D);
            DiffieHellman = new DiffieHellman();
        }

        private static string GetRsaStringEncrypted(string message)
        {
            byte[] m = Encoding.Default.GetBytes(message);
            byte[] c = Rsa.Sign(m);
            int blockSize = Rsa.GetBlockSize();

            if (c == null || c.Length > blockSize)
                throw new InvalidOperationException("RSA produced an invalid Diffie-Hellman block.");

            // BigInteger.getBytes() drops leading zero bytes. The Flash client
            // expects each RSA-encrypted DH parameter to retain the modulus' fixed size.
            if (c.Length != blockSize)
            {
                byte[] padded = new byte[blockSize];
                Buffer.BlockCopy(c, 0, padded, blockSize - c.Length, c.Length);
                c = padded;
            }

            return Converter.BytesToHexString(c);
        }

        public static string GetRsaDiffieHellmanPrimeKey()
        {
            string key = DiffieHellman.Prime.ToString(10);
            return GetRsaStringEncrypted(key);
        }

        public static string GetRsaDiffieHellmanGeneratorKey()
        {
            string key = DiffieHellman.Generator.ToString(10);
            return GetRsaStringEncrypted(key);
        }

        public static string GetRsaDiffieHellmanPublicKey()
        {
            string key = DiffieHellman.PublicKey.ToString(10);
            return GetRsaStringEncrypted(key);
        }

        public static BigInteger CalculateDiffieHellmanSharedKey(string publicKey)
        {
            try
            {
                byte[] cbytes = Converter.HexStringToBytes(publicKey);
                byte[] publicKeyBytes = Rsa.Verify(cbytes);
                string publicKeyString = Encoding.Default.GetString(publicKeyBytes);
                return DiffieHellman.CalculateSharedKey(new BigInteger(publicKeyString, 10));
            }
            catch
            {
                return 0;
            }
        }
    }
}
