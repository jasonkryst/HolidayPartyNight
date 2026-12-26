# Contributing

Thanks for helping! This project is **source-available, not open source**: see [LICENSE](LICENSE). You may fork it only to prepare a contribution that you send back here as a pull request.

## The deal

By opening a pull request you agree to section 4 of the [LICENSE](LICENSE):

- you wrote the contribution (or have the right to submit it), and it doesn't knowingly copy anyone else's work: no lyrics, film quotes, artwork or text taken from elsewhere;
- you keep your copyright, and you give the project owner a permanent, irrevocable license to use, change, relicense and distribute it, including commercially.

Each pull request has a checkbox confirming this.

## How

1. Fork the repository and create a branch.
2. Make your change. See [docs/architecture.md](docs/architecture.md) and, for a new game, [docs/adding-a-game.md](docs/adding-a-game.md).
3. Check it: `dotnet test` (server) and `npm run lint && npm run build` in `src/client`.
4. Open a pull request with a [conventional commit](https://www.conventionalcommits.org/) title, like `feat: …` or `fix: …`. CI must pass before it can merge.

When you no longer need your fork to contribute, please delete it.
