using System;
using System.Net;
using System.Threading.Tasks;
using NBitcoin.Altcoins;
using NBitcoin.RPC;
using Newtonsoft.Json.Linq;
using Xunit;

namespace NBitcoin.Tests
{
    public class TrianglesDaemonLabTests
    {
        // Run explicitly against the disposable, network-isolated v6.2.6.8 daemon.
        [Fact]
        [Trait("TRIIsolatedDaemon", "TRIIsolatedDaemon")]
        public async Task ClassicDaemonWireCompatibility()
        {
            var endpoint = Environment.GetEnvironmentVariable("TRI_LAB_RPC");
            Assert.False(string.IsNullOrEmpty(endpoint), "Run via the isolated daemon lab script.");
            var uri = new Uri(endpoint);
            Assert.Equal(IPAddress.Loopback.ToString(), uri.Host);
            var network = TrianglesNetwork.Instance.Mainnet;
            var rpc = new RPCClient(new NetworkCredential("fixture",
                Environment.GetEnvironmentVariable("TRI_LAB_PASSWORD")), uri, network);
            var adapter = new TrianglesRpcClient(rpc);

            Assert.Equal(0, await adapter.GetBlockCountAsync());
            var connections = await rpc.SendCommandAsync("getconnectioncount");
            Assert.Equal(0, (int)connections.Result);
            var genesisId = uint256.Parse(TrianglesNetwork.GenesisHash);
            var actualId = await rpc.SendCommandAsync("getblockhash", 0);
            Assert.Equal(genesisId.ToString(), actualId.Result.ToString());
            var genesis = await adapter.GetBlockAsync(genesisId);
            Assert.Equal(TrianglesNetwork.GenesisHex, NBitcoin.DataEncoders.Encoders.Hex.EncodeData(genesis.ToBytes()));
            Assert.True(genesis.CheckMerkleRoot());

            // Synthetic prevout, generated test key, no chain funds and never broadcast.
            using var key = new Key();
            var prev = new OutPoint(uint256.Parse(new string('1', 64)), 0);
            var destination = key.PubKey.GetAddress(ScriptPubKeyType.Legacy, network);
            var inputs = new JArray(new JObject { ["txid"] = prev.Hash.ToString(), ["vout"] = 0 });
            var outputs = new JObject { [destination.ToString()] = 1.234567m };
            var created = await rpc.SendCommandAsync("createrawtransaction", inputs, outputs);
            var tx = TrianglesTransaction.Parse(created.Result.ToString());
            Assert.Single(tx.Inputs);
            Assert.Single(tx.Outputs);
            Assert.Equal(prev, tx.Inputs[0].PrevOut);
            Assert.Equal(1.234567m, TrianglesTransaction.ToTri(tx.Outputs[0].Value));
            Assert.Equal(destination.ScriptPubKey, tx.Outputs[0].ScriptPubKey);

            var decoded = (await rpc.SendCommandAsync("decoderawtransaction",
                NBitcoin.DataEncoders.Encoders.Hex.EncodeData(tx.ToBytes()))).Result;
            Assert.Equal(tx.GetHash().ToString(), (string)decoded["txid"]);
            Assert.Equal(tx.Time, (uint)decoded["time"]);
            Assert.Equal(1.234567m, (decimal)decoded["vout"][0]["value"]);

            var previousOutput = new TxOut(TrianglesTransaction.FromTri(2m), destination.ScriptPubKey);
            var coin = new Coin(prev, previousOutput);
            var previous = new JArray(new JObject {
                ["txid"] = prev.Hash.ToString(), ["vout"] = 0,
                ["scriptPubKey"] = destination.ScriptPubKey.ToHex()
            });
            var wif = new JArray(key.GetWif(network).ToString());
            foreach (var mode in new[] { "ALL", "NONE", "SINGLE", "ALL|ANYONECANPAY", "NONE|ANYONECANPAY", "SINGLE|ANYONECANPAY" })
            {
                var signed = (await rpc.SendCommandAsync("signrawtransaction",
                    NBitcoin.DataEncoders.Encoders.Hex.EncodeData(tx.ToBytes()), previous, wif, mode)).Result;
                Assert.True((bool)signed["complete"]);
                var daemonTx = TrianglesTransaction.Parse((string)signed["hex"]);
                Assert.Equal(tx.Time, daemonTx.Time);
                Assert.True(daemonTx.Inputs.FindIndexedInput(0).VerifyScript(coin, ScriptVerify.P2SH));
                daemonTx.Time++;
                Assert.False(daemonTx.Inputs.FindIndexedInput(0).VerifyScript(coin, ScriptVerify.P2SH));
            }

            // Conversely, the daemon should keep and recognize a valid SDK signature.
            var input = tx.Inputs.FindIndexedInput(0);
            tx.Inputs[0].ScriptSig = PayToPubkeyHashTemplate.Instance.GenerateScriptSig(input.Sign(key, coin), key.PubKey);
            var checkedByDaemon = (await rpc.SendCommandAsync("signrawtransaction",
                NBitcoin.DataEncoders.Encoders.Hex.EncodeData(tx.ToBytes()), previous, new JArray(), "ALL")).Result;
            Assert.True((bool)checkedByDaemon["complete"]);
            var checkedTx = TrianglesTransaction.Parse((string)checkedByDaemon["hex"]);
            Assert.Equal(tx.GetHash(), checkedTx.GetHash());
            Assert.Equal(0, await adapter.GetBlockCountAsync());
        }
    }
}
