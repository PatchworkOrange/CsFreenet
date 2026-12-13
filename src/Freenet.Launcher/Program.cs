// Starts a Freenet node from freenet.ini (or the file given) in the current directory and runs
// until Ctrl+C / SIGTERM. Port of freenet.node.NodeStarter.main without the Tanuki wrapper: run it
// under systemd, a Windows service host, or a terminal.
return Freenet.Node.NodeStarter.Main(args);
