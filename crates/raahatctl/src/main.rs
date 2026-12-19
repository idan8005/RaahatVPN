use anyhow::{Context, Result};
use clap::{Parser, Subcommand};
use raahat_core::{config::ServerConfig, identity::KeyPair};
use std::{
    fs::{self, OpenOptions},
    io::Write,
    path::{Path, PathBuf},
};

#[derive(Debug, Parser)]
#[command(
    name = "raahatctl",
    version,
    about = "Raahat VPN administration utility"
)]
struct Cli {
    #[command(subcommand)]
    command: Command,
}

#[derive(Debug, Subcommand)]
enum Command {
    /// Generate a WireGuard client identity. Private files use mode 0600 on Unix.
    Keygen {
        #[arg(long, default_value = "./raahat-keys")]
        output_dir: PathBuf,
    },
    /// Validate server TOML without printing endpoint or key material.
    ValidateServer {
        #[arg(long)]
        config: PathBuf,
    },
}

fn main() -> Result<()> {
    match Cli::parse().command {
        Command::Keygen { output_dir } => generate_keys(&output_dir),
        Command::ValidateServer { config } => validate_server(&config),
    }
}

fn generate_keys(output_dir: &Path) -> Result<()> {
    fs::create_dir_all(output_dir)
        .with_context(|| format!("cannot create {}", output_dir.display()))?;
    set_private_directory_permissions(output_dir)?;
    let pair = KeyPair::generate();
    let private = pair.private_key_base64();
    let public = pair.public_key_base64();
    write_new_private_file(&output_dir.join("client-private.key"), private.as_bytes())?;
    write_new_public_file(&output_dir.join("client-public.key"), public.as_bytes())?;
    println!("Client identity created.");
    println!("Public key: {public}");
    println!(
        "Private key file: {}/client-private.key",
        output_dir.display()
    );
    println!("Private key was not printed. Keep the file private.");
    Ok(())
}

fn validate_server(path: &Path) -> Result<()> {
    let input =
        fs::read_to_string(path).with_context(|| format!("cannot read {}", path.display()))?;
    let config = ServerConfig::parse_toml(&input)?;
    println!(
        "Configuration is valid. Port: {}. Peers: {}. No key or endpoint values were printed.",
        config.listen_port,
        config.peers.len()
    );
    Ok(())
}

fn write_new_private_file(path: &Path, bytes: &[u8]) -> Result<()> {
    let mut options = OpenOptions::new();
    options.write(true).create_new(true);
    #[cfg(unix)]
    {
        use std::os::unix::fs::OpenOptionsExt;
        options.mode(0o600);
    }
    let mut file = options
        .open(path)
        .with_context(|| format!("cannot safely create {}", path.display()))?;
    file.write_all(bytes)?;
    file.sync_all()?;
    Ok(())
}

fn write_new_public_file(path: &Path, bytes: &[u8]) -> Result<()> {
    let mut options = OpenOptions::new();
    options.write(true).create_new(true);
    #[cfg(unix)]
    {
        use std::os::unix::fs::OpenOptionsExt;
        options.mode(0o644);
    }
    let mut file = options
        .open(path)
        .with_context(|| format!("cannot create {}", path.display()))?;
    file.write_all(bytes)?;
    file.sync_all()?;
    Ok(())
}

fn set_private_directory_permissions(path: &Path) -> Result<()> {
    #[cfg(unix)]
    {
        use std::os::unix::fs::PermissionsExt;
        fs::set_permissions(path, fs::Permissions::from_mode(0o700))?;
    }
    #[cfg(not(unix))]
    let _ = path;
    Ok(())
}
