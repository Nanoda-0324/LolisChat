#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace LolisChat.Features.Play
{
    /// <summary>一回合亮出来的：两边出的（<see cref="Game.Faces"/> 里第几样）、归谁。</summary>
    public sealed record Round(int Hers, int His, Side Winner);

    /// <summary>一局的结果。</summary>
    public sealed record MatchResult(Game Game, int His, int Hers)
    {
        public bool HeWon => His > Hers;
    }

    /// <summary>
    /// 一局。她这回合出什么在他出手**之前**就定好了（<see cref="Play"/> 里只拿来比，比完才定下一回合的），所以不会偷看，也不让着他；
    /// 靠运气的（骰子）他那颗也由程序掷，在她的后面。平了重来，不计分。
    /// 不管线程：都在界面线程上用。
    /// </summary>
    public sealed class Match
    {
        private readonly Func<int, int> _pick;
        private readonly List<Round> _rounds = new List<Round>();
        private int _hers;
        private bool _settled;

        /// <param name="pick">给 n，随机回 0 到 n-1（真的用 RandomNumberGenerator，测试里定死）。</param>
        public Match(Game game, Func<int, int> pick)
        {
            Game = game;
            _pick = pick;
            _hers = pick(game.Faces.Count);
        }

        public Game Game { get; }
        public IReadOnlyList<Round> Rounds => _rounds;
        public int HisWins => _rounds.Count(r => r.Winner == Side.His);
        public int HerWins => _rounds.Count(r => r.Winner == Side.Hers);
        public bool Over => HisWins >= Game.Wins || HerWins >= Game.Wins;

        /// <summary>他出手了。move：第几样；靠运气的游戏不看它。已经分出胜负、没有这一样：null，什么都不变。</summary>
        public Round? Play(int move = 0)
        {
            if (Over) return null;
            int his = Game.Throw != null ? _pick(Game.Faces.Count) : move;
            if (his < 0 || his >= Game.Faces.Count) return null;
            var r = new Round(_hers, his, Game.Judge(_hers, his));
            _rounds.Add(r);
            if (!Over) _hers = _pick(Game.Faces.Count);
            return r;
        }

        /// <summary>还没分出胜负时，实况里的一句。</summary>
        public string Fragment() => $"你们正在玩{Game.Name}（{Game.Rule}）" + (HisWins + HerWins > 0 ? $"，现在你 {HerWins}:{HisWins}" : "");

        /// <summary>结算：分出胜负后第一次给结果，以后都是 null（连点、卡片收到一半又点，都只算一次）。</summary>
        public MatchResult? Settle()
        {
            if (!Over || _settled) return null;
            _settled = true;
            return new MatchResult(Game, HisWins, HerWins);
        }
    }
}
